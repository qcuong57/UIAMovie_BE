namespace UIAMovie.Domain.Entities;

/// <summary>Idempotent analytics projection of a successfully counted view event.</summary>
public sealed class ProcessedViewEvent
{
    public Guid Id { get; set; }
    public string ContentType { get; set; } = string.Empty;
    public Guid ContentId { get; set; }
    public DateOnly ViewDate { get; set; }
    public DateTime OccurredAtUtc { get; set; }
}
