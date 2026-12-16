using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Shared.Results;

namespace Shared.Http;

public static class ApiProblem
{
    public static int StatusCode(ErrorType type) => type switch
    {
        ErrorType.Validation => 400,
        ErrorType.Unauthorized => 401,
        ErrorType.Forbidden => 403,
        ErrorType.NotFound => 404,
        ErrorType.Conflict => 409,
        ErrorType.Unavailable => 503,
        _ => throw new ArgumentOutOfRangeException(nameof(type))
    };

    public static ProblemDetails Create(HttpContext context, int status, string? title = null, string? detail = null) => new()
    {
        Type = "about:blank",
        Status = status,
        Title = title ?? ReasonPhrases.GetReasonPhrase(status),
        Detail = detail ?? ReasonPhrases.GetReasonPhrase(status),
        Instance = context.Request.Path,
        Extensions = { ["correlationId"] = Shared.Observability.Correlation.Id }
    };

    public static Task WriteAsync(HttpContext context, int status, string? title = null, string? detail = null,
        CancellationToken cancellationToken = default)
    {
        context.Response.StatusCode = status;
        return context.Response.WriteAsJsonAsync(Create(context, status, title, detail),
            options: null, contentType: "application/problem+json", cancellationToken: cancellationToken);
    }
}
