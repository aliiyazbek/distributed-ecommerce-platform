using Microsoft.Extensions.Options;
using System.Net;
using System.Net.Mail;
using Modules.Notifications.Interfaces;

namespace Modules.Notifications.Services;

public class NotificationService(IOptions<SmtpOptions> options) : INotificationService
{
    public async Task SendEmailAsync(string to, string subject, string body)
    {
        var settings = options.Value;
        var senderEmail = settings.FromAddress;

        using var client = new SmtpClient(settings.Host, settings.Port)
        {
            UseDefaultCredentials = false,
            EnableSsl = settings.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network
        };
        var username = settings.UserName;
        if (!string.IsNullOrWhiteSpace(username))
            client.Credentials = new NetworkCredential(username, settings.Password);
        
        using var mailMessage = new MailMessage(
            from: senderEmail,
            to: to,
            subject: subject,
            body: body
        );

        await client.SendMailAsync(mailMessage);
    }
}
