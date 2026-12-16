using Microsoft.AspNetCore.Mvc;
using Shared.Results;
using Shared.Http;

namespace Shared.Controllers;

[ApiController]
public abstract class BaseController : ControllerBase
{
    protected IActionResult ToActionResult<T>(Result<T> result)
    {
        if (result.IsSuccess) return Ok(result.Value);
        return ProblemResponse(ApiProblem.StatusCode(result.Error.Type), result.Error.Title, result.Error.Detail);
    }

    // A single unified method to format all business errors across all modules
    protected IActionResult ProblemResponse(int statusCode, string title, string? detail)
    {
        return new ObjectResult(Shared.Http.ApiProblem.Create(HttpContext, statusCode, title, detail))
        {
            StatusCode = statusCode,
            ContentTypes = { "application/problem+json" }
        };
    }
}
