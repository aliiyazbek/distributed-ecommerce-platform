using System.ComponentModel.DataAnnotations;

namespace Modules.Notifications.Contracts;

public record SendEmailRequest([Required, EmailAddress] string ToEmail, string Subject, string Message);
