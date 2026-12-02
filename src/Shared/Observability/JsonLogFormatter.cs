using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;

namespace Shared.Observability;

public sealed class JsonLogFormatterOptions : ConsoleFormatterOptions
{
    public string Service { get; set; } = "unknown";
}

public sealed class JsonLogFormatter(IOptions<JsonLogFormatterOptions> options) : ConsoleFormatter(FormatterName)
{
    public const string FormatterName = "json-redacted";

    private static readonly JsonWriterOptions WriterOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
        { "timestamp", "level", "service", "instance", "correlationId", "category", "message", "exception" };

    private readonly string _service = options.Value.Service;
    private readonly string _instance = Environment.MachineName;

    public override void Write<TState>(in LogEntry<TState> logEntry, IExternalScopeProvider? scopeProvider, TextWriter textWriter)
    {
        var message = logEntry.Formatter(logEntry.State, logEntry.Exception);
        if (string.IsNullOrEmpty(message) && logEntry.Exception is null) return;

        var properties = logEntry.State as IReadOnlyList<KeyValuePair<string, object?>>;
        var buffer = new ArrayBufferWriter<byte>(512);

        using (var json = new Utf8JsonWriter(buffer, WriterOptions))
        {
            json.WriteStartObject();
            json.WriteString("timestamp", DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            json.WriteString("level", LevelName(logEntry.LogLevel));
            json.WriteString("service", _service);
            json.WriteString("instance", _instance);
            if (Correlation.Id is { } correlationId)
                json.WriteString("correlationId", correlationId);
            json.WriteString("category", logEntry.Category);
            json.WriteString("message", SensitiveData.RedactMessage(message ?? string.Empty, properties));

            if (properties is not null)
                WriteProperties(json, properties);

            if (logEntry.Exception is not null)
                json.WriteString("exception", SensitiveData.Redact(logEntry.Exception.ToString()));

            json.WriteEndObject();
        }

        textWriter.WriteLine(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    private static void WriteProperties(Utf8JsonWriter json, IReadOnlyList<KeyValuePair<string, object?>> properties)
    {
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, value) in properties)
        {
            var name = JsonNamingPolicy.CamelCase.ConvertName(key);
            if (key.StartsWith('{') || ReservedNames.Contains(name) || !written.Add(name)) continue;

            if (SensitiveData.IsSensitiveName(key))
            {
                json.WriteString(name, SensitiveData.Mask);
                continue;
            }

            switch (value)
            {
                case null: json.WriteNull(name); break;
                case bool flag: json.WriteBoolean(name, flag); break;
                case int number: json.WriteNumber(name, number); break;
                case long number: json.WriteNumber(name, number); break;
                case double number when double.IsFinite(number): json.WriteNumber(name, number); break;
                case decimal number: json.WriteNumber(name, number); break;
                case DateTime time: json.WriteString(name, time); break;
                case DateTimeOffset time: json.WriteString(name, time); break;
                case Guid id: json.WriteString(name, id); break;
                default: json.WriteString(name, SensitiveData.Redact(Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty)); break;
            }
        }
    }

    private static string LevelName(LogLevel level) => level switch
    {
        LogLevel.Trace => "trace",
        LogLevel.Debug => "debug",
        LogLevel.Information => "info",
        LogLevel.Warning => "warn",
        LogLevel.Error => "error",
        LogLevel.Critical => "fatal",
        _ => "none"
    };
}
