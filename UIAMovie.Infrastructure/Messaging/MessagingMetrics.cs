using System.Diagnostics.Metrics;

namespace UIAMovie.Infrastructure.Messaging;

public static class MessagingMetrics
{
    public const string MeterName = "UIAMovie.Messaging";
    private static readonly Meter Meter = new(MeterName, "1.0");
    private static readonly Counter<long> OutboxPublishes = Meter.CreateCounter<long>("messaging.outbox.publish");
    private static readonly Counter<long> ConsumerEvents = Meter.CreateCounter<long>("messaging.consumer.events");
    private static long _outboxPending;
    private static double _outboxOldestAgeSeconds;

    static MessagingMetrics()
    {
        Meter.CreateObservableGauge("messaging.outbox.pending", () => Interlocked.Read(ref _outboxPending), "{message}");
        Meter.CreateObservableGauge("messaging.outbox.oldest_age", () => Volatile.Read(ref _outboxOldestAgeSeconds), "s");
    }

    public static void SetOutboxBacklog(long pending, double oldestAgeSeconds)
    {
        Interlocked.Exchange(ref _outboxPending, pending);
        Volatile.Write(ref _outboxOldestAgeSeconds, oldestAgeSeconds);
    }

    public static void Publish(string result, string eventType) =>
        OutboxPublishes.Add(1, new KeyValuePair<string, object?>("result", result),
            new KeyValuePair<string, object?>("event.type", eventType));

    public static void Consumer(string result, string eventType) =>
        ConsumerEvents.Add(1, new KeyValuePair<string, object?>("result", result),
            new KeyValuePair<string, object?>("event.type", eventType));
}
