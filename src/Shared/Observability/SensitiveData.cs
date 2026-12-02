using System.Text.RegularExpressions;

namespace Shared.Observability;

public static partial class SensitiveData
{
    public const string Mask = "***";

    private static readonly string[] SensitiveNames =
        ["password", "passwd", "pwd", "secret", "token", "authorization", "apikey", "api_key", "cookie", "connectionstring", "credential"];

    public static bool IsSensitiveName(string name) =>
        SensitiveNames.Any(sensitive => name.Contains(sensitive, StringComparison.OrdinalIgnoreCase));

    public static string Redact(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;

        text = Jwt().Replace(text, Mask);
        text = BearerToken().Replace(text, m => $"{m.Groups[1].Value} {Mask}");
        return KeyValueSecret().Replace(text, m => $"{m.Groups[1].Value}{m.Groups[2].Value}{Mask}");
    }

    public static string RedactMessage(string message, IReadOnlyList<KeyValuePair<string, object?>>? properties)
    {
        if (properties is not null)
        {
            foreach (var (name, value) in properties)
            {
                if (IsSensitiveName(name) && value?.ToString() is { } secret && !string.IsNullOrWhiteSpace(secret))
                    message = message.Replace(secret, Mask, StringComparison.Ordinal);
            }
        }

        return Redact(message);
    }

    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]{4,}\.[A-Za-z0-9_-]*")]
    private static partial Regex Jwt();

    [GeneratedRegex(@"\b(Bearer)\s+(?!\*\*\*)[A-Za-z0-9._~+/=-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex BearerToken();

    [GeneratedRegex(@"\b(password|passwd|pwd|secret|token|access_token|refresh_token|api[_-]?key)\b([""']?\s*[:=]\s*[""']?)(?!\*\*\*)[^\s""'&;,}]+", RegexOptions.IgnoreCase)]
    private static partial Regex KeyValueSecret();
}
