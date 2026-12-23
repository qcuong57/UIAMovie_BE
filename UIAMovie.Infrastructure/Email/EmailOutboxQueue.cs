using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using UIAMovie.Application.Interfaces;
using UIAMovie.Domain.Entities;
using UIAMovie.Infrastructure.Data;
using UIAMovie.Infrastructure.Messaging;

namespace UIAMovie.Infrastructure.Email;

public sealed class EmailOutboxQueue : IEmailQueue
{
    private const string EventType = "email.otp-requested.v1";
    private readonly MovieDbContext _db;
    private readonly IDataProtector _protector;
    private readonly RabbitMqConnectionProvider _connections;

    public EmailOutboxQueue(MovieDbContext db, IDataProtectionProvider provider, RabbitMqConnectionProvider connections)
    {
        _db = db;
        _protector = provider.CreateProtector("UIAMovie.EmailOtp.v1");
        _connections = connections;
    }

    public async Task EnqueueOtpEmailAsync(string kind, string email, string otp, CancellationToken cancellationToken = default)
    {
        if (kind is not ("register" or "reset" or "otp")) throw new ArgumentOutOfRangeException(nameof(kind));
        if (!_connections.IsConfigured) throw new InvalidOperationException("RabbitMQ must be configured to enqueue OTP emails.");
        var id = Guid.NewGuid();
        var ttl = kind == "otp" ? TimeSpan.FromMinutes(5) : TimeSpan.FromMinutes(10);
        var payload = JsonSerializer.Serialize(new EmailOtpMessage(id, kind, email, _protector.Protect(otp), DateTime.UtcNow.Add(ttl)));
        _db.OutboxMessages.Add(new OutboxMessage { Id = id, EventType = EventType, Payload = payload });
        await _db.SaveChangesAsync(cancellationToken);
    }

    public sealed record EmailOtpMessage(Guid EventId, string Kind, string Email, string ProtectedOtp, DateTime ExpiresAtUtc);
}
