using Asp.Versioning;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc;
using Modules.Notifications.Contracts;
using Modules.Notifications.Interfaces;

namespace Modules.Notifications.Controllers;

[ApiController]
[ApiVersion("1.0")]
[Authorize(Roles = "Admin")]
[Route("api/v{version:apiVersion}/notifications")]
public class NotificationsController : ControllerBase
{
    private readonly INotificationService _notificationService;
    private readonly SmtpOptions _smtp;

    public NotificationsController(INotificationService notificationService, IOptions<SmtpOptions> options)
    {
        _notificationService = notificationService;
        _smtp = options.Value;
    }

    [HttpPost("send")]
    public async Task<IActionResult> SendEmail([FromForm] SendEmailRequest request)
    {
        var targetEmail = request.ToEmail;

        await _notificationService.SendEmailAsync(targetEmail, request.Subject, request.Message);
        
        return Ok(new { 
            Message = "Email dispatched successfully.",
            Sender = _smtp.FromAddress,
            Recipient = targetEmail 
        });
    }
}
