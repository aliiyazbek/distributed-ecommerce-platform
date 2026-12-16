using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.RateLimiting;
using Asp.Versioning;
using Modules.Users;
using Modules.Users.Persistence;
using Modules.Products;
using Modules.Orders;
using Modules.Notifications;
using Shared;
using Modules.Users.Interfaces;
using Microsoft.OpenApi;
using OpenTelemetry.Metrics;
using Shared.Caching;
using Shared.Data;
using Shared.Http;
using Shared.Observability;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

builder.Logging.AddRedactedJsonConsole("ecommerce-api");

builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics
        .AddMeter("Microsoft.AspNetCore.Hosting", "Microsoft.AspNetCore.Http.Connections", "System.Net.Http", "System.Runtime")
        .AddPrometheusExporter());

builder.Services.AddTransient<CorrelationIdHandler>();
builder.Services.ConfigureHttpClientDefaults(http => http.AddHttpMessageHandler<CorrelationIdHandler>());

// 1. Database Configuration
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
                       ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found.");

// Users always use the primary (login and the duplicate-email check must see the latest data).
// Products and Orders register their own primary + read-replica contexts in their modules.
builder.Services.AddDbContext<UsersDbContext>(options =>
    options.UseNpgsql(connectionString, b => b.MigrationsAssembly("Modules.Users")));

// 2. Swagger & Controllers
builder.Services.AddControllers().ConfigureApiBehaviorOptions(options =>
{
    options.InvalidModelStateResponseFactory = context =>
    {
        var problem = ApiProblem.Create(context.HttpContext, 400, "Validation failed",
            string.Join(" ", context.ModelState.Values.SelectMany(value => value.Errors)
                .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage) ? "Invalid request value." : error.ErrorMessage)));
        problem.Extensions["errors"] = context.ModelState.Where(entry => entry.Value!.Errors.Count > 0)
            .ToDictionary(entry => entry.Key, entry => entry.Value!.Errors
                .Select(error => string.IsNullOrWhiteSpace(error.ErrorMessage) ? "Invalid request value." : error.ErrorMessage).ToArray());
        return new Microsoft.AspNetCore.Mvc.ObjectResult(problem)
        {
            StatusCode = 400,
            ContentTypes = { "application/problem+json" }
        };
    };
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        Description = "Paste the token returned by POST /api/v1/users/login"
    });
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document)] = []
    });
});

// 3. Unified Error Handling (Requirement 1)
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Type = "about:blank";
    context.ProblemDetails.Status ??= context.HttpContext.Response.StatusCode;
    context.ProblemDetails.Title ??= Microsoft.AspNetCore.WebUtilities.ReasonPhrases.GetReasonPhrase(context.ProblemDetails.Status.Value);
    context.ProblemDetails.Detail ??= context.ProblemDetails.Title;
    context.ProblemDetails.Instance = context.HttpContext.Request.Path;
    context.ProblemDetails.Extensions["correlationId"] = Shared.Observability.Correlation.Id;
});

// 4. API Versioning (Requirement 1)
builder.Services.AddApiVersioning(options =>
{
    options.DefaultApiVersion = new ApiVersion(1, 0);
    options.AssumeDefaultVersionWhenUnspecified = true;
    options.ReportApiVersions = true;
}).AddMvc().AddApiExplorer(options =>
{
    options.GroupNameFormat = "'v'VVV";
    options.SubstituteApiVersionInUrl = true;
});

// 4b. Forwarded Headers for Nginx Reverse Proxy (Requirement 5)
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1; // Trust only the single Nginx reverse proxy hop
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

// 5. JWT Authentication
builder.Services.AddOptions<JwtOptions>()
    .BindConfiguration(JwtOptions.SectionName)
    .PostConfigure(options =>
    {
        if (builder.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(options.Key))
            options.Key = "super_secret_key_that_must_be_at_least_32_characters_long_for_hs256!"; // Development only.
    })
    .Validate(options => !string.IsNullOrWhiteSpace(options.Key) && options.Key.Length >= 32,
        "Jwt:Key must contain at least 32 characters; configure a secret outside Development.")
    .Validate(options => !string.IsNullOrWhiteSpace(options.Issuer) && !string.IsNullOrWhiteSpace(options.Audience),
        "Jwt:Issuer and Jwt:Audience are required.")
    .Validate(options => options.ExpirationMinutes is > 0 and <= 1440, "Jwt:ExpirationMinutes must be between 1 and 1440.")
    .ValidateOnStart();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.Events = new JwtBearerEvents
        {
            OnChallenge = context =>
            {
                context.HandleResponse();
                context.Response.Headers.WWWAuthenticate = "Bearer";
                return ApiProblem.WriteAsync(context.HttpContext, 401, detail: "Authentication is required.");
            },
            OnForbidden = context => ApiProblem.WriteAsync(context.HttpContext, 403,
                detail: "You do not have permission to perform this action."),
            OnTokenValidated = context =>
            {
                if (!Guid.TryParse(context.Principal?.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out _))
                    context.Fail("A valid user identifier is required.");
                return Task.CompletedTask;
            },
            OnMessageReceived = context =>
            {
                var accessToken = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(accessToken) && context.Request.Path.StartsWithSegments("/hubs"))
                {
                    context.Token = accessToken;
                }
                return Task.CompletedTask;
            }
        };
    });
builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IOptions<JwtOptions>>((bearer, options) =>
    {
        var jwt = options.Value;
        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.Key)),
            ValidateIssuer = true,
            ValidIssuer = jwt.Issuer,
            ValidateAudience = true,
            ValidAudience = jwt.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero
        };
    });
builder.Services.AddAuthorization(options =>
    options.FallbackPolicy = new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

// 6. Fallback Local Rate Limiting (RedisAuthRateLimiterMiddleware enforces the global limit across instances)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, cancellationToken) =>
    {
        var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var remaining)
            ? Math.Max(1, (int)Math.Ceiling(remaining.TotalSeconds)) : 10;
        context.HttpContext.Response.Headers.RetryAfter = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return new ValueTask(ApiProblem.WriteAsync(context.HttpContext, 429,
            detail: "Rate limit exceeded. Please try again later.", cancellationToken: cancellationToken));
    };

    options.AddPolicy("auth-limit", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown_ip",
            factory: partition => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromSeconds(10),
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                QueueLimit = 0
            }));
});

// Per-request record of cache hits/misses, read by CacheStatusHeaderMiddleware
builder.Services.AddScoped<CacheStatus>();

// One shared "is Redis down?" switch for the whole app
var cacheCooldown = TimeSpan.FromSeconds(builder.Configuration.GetValue("Caching:FailureCooldownSeconds", 30));
builder.Services.AddSingleton(new CacheCircuitBreaker(cacheCooldown));

// 6b. Redis (Requirements 3 & 5)
var redisConnectionString = builder.Configuration["Redis:ConnectionString"] ?? "localhost:6379,abortConnect=false";
var redis = ConnectionMultiplexer.Connect(redisConnectionString);
builder.Services.AddSingleton<IConnectionMultiplexer>(redis);
builder.Services.AddStackExchangeRedisCache(options =>
{
    options.ConnectionMultiplexerFactory = () => Task.FromResult<IConnectionMultiplexer>(redis);
    options.InstanceName = "ecommerce:";
});

// 6c. Read replica routing (Requirement 3)
builder.Services.AddReadReplicaRouting(builder.Configuration);

// 7. Register Modules & MediatR
builder.Services.AddUsersModule();
builder.Services.AddProductsModule(builder.Configuration, connectionString);
builder.Services.AddOrdersModule(builder.Configuration, connectionString);
builder.Services.AddNotificationsModule(builder.Configuration);
builder.Services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblies(AppDomain.CurrentDomain.GetAssemblies()));

var app = builder.Build();

// 8. Middleware Pipeline (Order is strictly critical)
app.UseForwardedHeaders(); // Must run first so client IP reflects the real caller behind Nginx
app.UseMiddleware<CorrelationIdMiddleware>();

// Expose instance name for load-distribution proof (Requirement 5)
var instanceId = Environment.MachineName;
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Instance-Id"] = instanceId;
        return Task.CompletedTask;
    });
    await next();
});

app.UseMiddleware<CacheStatusHeaderMiddleware>(); // X-Cache: HIT | MISS | BYPASS
app.UseMiddleware<ReadSourceHeaderMiddleware>();  // X-Db-Read: REPLICA | PRIMARY

// Apply Security Headers (Requirement 1)
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["X-Frame-Options"] = "DENY";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        return Task.CompletedTask;
    });
    await next();
});

app.UseStatusCodePages(context => ApiProblem.WriteAsync(context.HttpContext,
    context.HttpContext.Response.StatusCode));

app.UseExceptionHandler(); // Catches all errors and routes them to GlobalExceptionHandler

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("ASPNETCORE_HTTPS_PORTS")))
{
    app.UseHttpsRedirection();
}

app.UseStaticFiles();

app.UseRouting();
app.UseMiddleware<RedisAuthRateLimiterMiddleware>(); // Shared auth rate limit across all 3 API instances
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapNotificationsHubs();
app.MapPrometheusScrapingEndpoint().AllowAnonymous().DisableHttpMetrics();

app.Run();
