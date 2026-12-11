namespace UIAMovie.Domain.Entities;

/// <summary>
/// Server-confirmed playback funnel event. Raw user, guest and token values are never stored.
/// </summary>
public class PlaybackTelemetryEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string EventType { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public Guid? ContentId { get; set; }
    public string? AnonymousHash { get; set; }
    public string? SourceSessionId { get; set; }
    public string? EventKey { get; set; }
    public string? ErrorCode { get; set; }
    public string? Device { get; set; }
    public string? Browser { get; set; }
    public int? WatchSeconds { get; set; }
    public int? DurationSeconds { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.UtcNow;
}
