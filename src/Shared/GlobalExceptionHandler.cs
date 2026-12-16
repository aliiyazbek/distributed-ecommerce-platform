using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;

namespace Shared;

public class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "An unexpected system crash occurred.");

        await Shared.Http.ApiProblem.WriteAsync(httpContext, 500,
            detail: "An unexpected error occurred. Please try again later.", cancellationToken: cancellationToken);

        return true; // Tells .NET we successfully handled the crash
    }
}