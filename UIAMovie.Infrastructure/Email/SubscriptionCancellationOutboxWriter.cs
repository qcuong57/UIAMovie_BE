using System.Text.Json;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Domain.Entities;
using UIAMovie.Infrastructure.Data;

namespace UIAMovie.Infrastructure.Email;

public sealed class SubscriptionCancellationOutboxWriter : ISubscriptionCancellationNotifier
{
    public const string EventType = "subscriptions.premium-cancelled.v1";
    private readonly MovieDbContext _db;

    public SubscriptionCancellationOutboxWriter(MovieDbContext db) => _db = db;

    public Task EnqueueAsync(SubscriptionCancellationEmailModel model, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var eventId = Guid.NewGuid();
        var payload = JsonSerializer.Serialize(new SubscriptionCancelledEvent(eventId, model));
        _db.OutboxMessages.Add(new OutboxMessage
        {
            Id = eventId,
            EventType = EventType,
            Payload = payload,
            OccurredAtUtc = DateTime.UtcNow
        });
        return Task.CompletedTask;
    }

    public sealed record SubscriptionCancelledEvent(Guid EventId, SubscriptionCancellationEmailModel Email);
}
