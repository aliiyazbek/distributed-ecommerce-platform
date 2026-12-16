namespace Shared;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";
    public string Key { get; set; } = string.Empty;
    public string Issuer { get; set; } = "ecommerce-api";
    public string Audience { get; set; } = "ecommerce-clients";
    public int ExpirationMinutes { get; set; } = 120;
}
