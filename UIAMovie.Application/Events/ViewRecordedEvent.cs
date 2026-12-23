namespace UIAMovie.Application.Events;

public sealed record ViewRecordedEvent(
    Guid EventId,
    string ContentType,
    Guid ContentId,
    Guid ViewSessionId,
    DateOnly ViewDate,
    DateTime OccurredAtUtc);
