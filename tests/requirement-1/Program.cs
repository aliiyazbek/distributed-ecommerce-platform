using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Modules.Orders.Authorization;
using Modules.Orders.Contracts;
using Modules.Products.Contracts;
using Modules.Products.Validation;
using Modules.Products.Validators;
using Shared;
using Shared.Controllers;
using Shared.Http;
using Shared.Observability;
using Shared.Results;

var checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception($"FAIL: {name}");
    Console.WriteLine($"PASS: {name}");
    checks++;
}

using var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
using var correlation = Correlation.Begin("requirement-1-check");
var controller = new ResultController { ControllerContext = new ControllerContext { HttpContext = Context() } };
var errors = new[] { Error.Validation("Invalid"), Error.Unauthorized(), Error.Forbidden(), Error.NotFound("Missing"), Error.Conflict("Duplicate"), Error.Unavailable("Offline") };
var statuses = new[] { 400, 401, 403, 404, 409, 503 };
for (var i = 0; i < errors.Length; i++)
{
    var result = (ObjectResult)controller.Convert(Result<string>.Failure(errors[i]));
    var problem = (ProblemDetails)result.Value!;
    Check(result.StatusCode == statuses[i] && problem.Status == statuses[i] &&
        problem.Instance == "/checks" && (string?)problem.Extensions["correlationId"] == Correlation.Id &&
        result.ContentTypes.Contains("application/problem+json"), $"typed {errors[i].Type} maps to {statuses[i]} ProblemDetails");
}
Check(controller.Convert(Result<string>.Success("payload")) is OkObjectResult { Value: "payload" }, "successful payload stays unwrapped");
try { _ = Result<string>.Failure(errors[0]).Value; Check(false, "failure has no value"); }
catch (InvalidOperationException) { Check(true, "failure has no value"); }

foreach (var status in new[] { 400, 401, 403, 404, 409, 429, 500, 503 })
{
    var context = Context();
    await ApiProblem.WriteAsync(context, status);
    context.Response.Body.Position = 0;
    var json = await JsonDocument.ParseAsync(context.Response.Body);
    Check(context.Response.ContentType?.StartsWith("application/problem+json") == true &&
        json.RootElement.GetProperty("status").GetInt32() == status &&
        json.RootElement.GetProperty("correlationId").GetString() == Correlation.Id &&
        json.RootElement.GetProperty("instance").GetString() == "/checks" &&
        json.RootElement.GetProperty("detail").GetString()?.Length > 0, $"serialized {status} has the shared error schema");
}
var crashContext = Context();
await new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance)
    .TryHandleAsync(crashContext, new Exception("private secret"), default);
crashContext.Response.Body.Position = 0;
Check(crashContext.Response.StatusCode == 500 && !new StreamReader(crashContext.Response.Body).ReadToEnd().Contains("private secret"), "500 hides exception details");

byte[] png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+aT1cAAAAASUVORK5CYII=");
IFormFile Image(string name, byte[] bytes) => new FormFile(new MemoryStream(bytes), 0, bytes.Length, "Image", name);
var createValidator = new CreateProductRequestValidator();
var updateValidator = new UpdateProductRequestValidator();
foreach (var (name, bytes, valid) in new (string, byte[], bool)[]
{
    ("valid.PNG", png, true), ("valid.jpeg", [0xff, 0xd8, 0xff, 0xe0], true),
    ("valid.webp", "RIFF0000WEBP"u8.ToArray(), true), ("spoof.png", "<html>bad</html>"u8.ToArray(), false),
    ("wrong.jpg", png, false), ("bad.svg", png, false), ("bad.html", png, false),
    ("empty.png", [], false), ("huge.png", new byte[ProductImage.MaxBytes + 1], false)
})
{
    var image = Image(name, bytes);
    Check(ProductImage.IsValid(image) == valid &&
        createValidator.Validate(new CreateProductRequest("Lamp", "Lamp", 1, "Home", 1, image)).IsValid == valid &&
        updateValidator.Validate(new UpdateProductRequest("Lamp", "Lamp", 1, "Home", image)).IsValid == valid,
        $"image content/extension/size: {name}");
}
Check(!createValidator.Validate(new CreateProductRequest("Lamp", "Lamp", 1, "Home", 1, null)).IsValid &&
    updateValidator.Validate(new UpdateProductRequest("Lamp", "Lamp", 1, "Home", null)).IsValid,
    "create requires image; update keeps existing image when omitted");

var owner = Guid.NewGuid();
var order = new OrderResponse(Guid.NewGuid(), owner, "Pending", 1, DateTime.UtcNow, null, []);
foreach (var (id, role, expected) in new[] { (owner.ToString(), "Customer", true), (Guid.NewGuid().ToString(), "Customer", false), (Guid.NewGuid().ToString(), "Admin", true), ("malformed", "Customer", false) })
{
    var principal = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, id), new Claim(ClaimTypes.Role, role) }, "checks"));
    var requirement = new OrderOwnerOrAdminRequirement();
    var context = new AuthorizationHandlerContext([requirement], principal, order);
    await new OrderOwnerOrAdminHandler().HandleAsync(context);
    Check(context.HasSucceeded == expected, $"order authorization: {role}, owner={id == owner.ToString()}");
}
Console.WriteLine($"{checks} checks passed.");

DefaultHttpContext Context()
{
    var context = new DefaultHttpContext { RequestServices = services };
    context.Request.Path = "/checks";
    context.Response.Body = new MemoryStream();
    return context;
}

sealed class ResultController : BaseController
{
    public IActionResult Convert<T>(Result<T> result) => ToActionResult(result);
}
