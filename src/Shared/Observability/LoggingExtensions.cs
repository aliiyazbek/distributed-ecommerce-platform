using Microsoft.Extensions.Logging;

namespace Shared.Observability;

public static class LoggingExtensions
{
    public static ILoggingBuilder AddRedactedJsonConsole(this ILoggingBuilder logging, string service)
    {
        logging.ClearProviders();
        logging.AddConsole(options => options.FormatterName = JsonLogFormatter.FormatterName);
        logging.AddConsoleFormatter<JsonLogFormatter, JsonLogFormatterOptions>(options => options.Service = service);
        return logging;
    }
}
