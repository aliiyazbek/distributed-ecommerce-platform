namespace Shared.Observability;

public static class Correlation
{
    public const string HeaderName = "X-Correlation-ID";
    private const int MaxLength = 64;

    private static readonly AsyncLocal<string?> CurrentId = new();

    public static string? Id => CurrentId.Value;

    public static IDisposable Begin(string? candidate)
    {
        var previous = CurrentId.Value;
        CurrentId.Value = IsValid(candidate) ? candidate : Guid.NewGuid().ToString("N");
        return new Scope(previous);
    }

    public static bool IsValid(string? value) =>
        !string.IsNullOrEmpty(value)
        && value.Length <= MaxLength
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');

    private sealed class Scope(string? previous) : IDisposable
    {
        public void Dispose() => CurrentId.Value = previous;
    }
}
