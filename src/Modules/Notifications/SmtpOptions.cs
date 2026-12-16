using System.Net.Mail;

namespace Modules.Notifications;

public sealed class SmtpOptions
{
    public const string SectionName = "Notifications:Smtp";
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string FromAddress { get; set; } = string.Empty;
    // Preserve the original Smtp:From and Smtp:EnableSsl configuration keys.
    public string From { get => FromAddress; set => FromAddress = value; }
    public bool EnableSsl { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? ProductAnnouncementRecipient { get; set; }

    public bool IsValid() => !string.IsNullOrWhiteSpace(Host) && Port is >= 1 and <= 65535 &&
        MailAddress.TryCreate(FromAddress, out _) &&
        (string.IsNullOrWhiteSpace(UserName) || !string.IsNullOrWhiteSpace(Password)) &&
        (string.IsNullOrWhiteSpace(ProductAnnouncementRecipient) || MailAddress.TryCreate(ProductAnnouncementRecipient, out _));
}
