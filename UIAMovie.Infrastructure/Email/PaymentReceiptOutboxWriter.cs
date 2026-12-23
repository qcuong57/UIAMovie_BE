using System.Text.Json;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Domain.Entities;
using UIAMovie.Infrastructure.Data;

namespace UIAMovie.Infrastructure.Email;

public sealed class PaymentReceiptOutboxWriter : IPaymentReceiptNotifier
{
    private readonly MovieDbContext _db;

    public PaymentReceiptOutboxWriter(MovieDbContext db) => _db = db;

    public Task EnqueueAsync(PaymentReceiptEmailModel model, CancellationToken cancellationToken = default)
    {
        var eventId = Guid.NewGuid();
        var payload = JsonSerializer.Serialize(new PaymentConfirmedEvent(eventId, model));
        _db.OutboxMessages.Add(new OutboxMessage
        {
            Id = eventId,
            EventType = "payments.payment-confirmed.v1",
            Payload = payload,
            OccurredAtUtc = DateTime.UtcNow
        });
        return Task.CompletedTask;
    }

    public sealed record PaymentConfirmedEvent(Guid EventId, PaymentReceiptEmailModel Receipt);
}
