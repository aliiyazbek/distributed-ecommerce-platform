using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Modules.Users.Contracts;
using Modules.Users.Interfaces;
using Microsoft.AspNetCore.RateLimiting;
using Shared.Controllers;
namespace Modules.Users.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Route("api/v{version:apiVersion}/users")]
[Route("api/users")] // Compatibility alias for existing clients.
public class UsersController : BaseController
{
    private readonly IAuthService _authService;

    // We depend entirely on the abstraction (IAuthService), not the concrete class.
    public UsersController(IAuthService authService)
    {
        _authService = authService;
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    public async Task<IActionResult> Register([FromBody] RegisterRequest request)
    {
        var result = await _authService.RegisterAsync(request);
        return result.IsSuccess ? StatusCode(201, result.Value) : ToActionResult(result);
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-limit")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        return ToActionResult(await _authService.LoginAsync(request));
    }
}
