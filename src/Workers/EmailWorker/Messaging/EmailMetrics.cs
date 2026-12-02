using System.Diagnostics.Metrics;

namespace EmailWorker.Messaging;

public static class EmailMetrics
{
    public const string MeterName = "EmailWorker";

    private static readonly Meter Meter = new(MeterName);

    private static readonly Counter<long> Messages = Meter.CreateCounter<long>(
        "email_worker.messages", description: "Order confirmation messages handled by this worker, by result");

    public static void Record(string result) => Messages.Add(1, new KeyValuePair<string, object?>("result", result));
}
