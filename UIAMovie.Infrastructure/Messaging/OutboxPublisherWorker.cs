using System.Collections.Concurrent;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using UIAMovie.Infrastructure.Data;

namespace UIAMovie.Infrastructure.Messaging;

public sealed class OutboxPublisherWorker : BackgroundService
{
    private const string ExchangeName = "uiamovie.events";
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RabbitMqConnectionProvider _connections;
    private readonly ILogger<OutboxPublisherWorker> _logger;
    private readonly string _workerId = Guid.NewGuid().ToString("N");
    private readonly ConcurrentDictionary<string, string> _returnedMessages = new();

    public OutboxPublisherWorker(IServiceScopeFactory scopeFactory, RabbitMqConnectionProvider connections,
        ILogger<OutboxPublisherWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _connections = connections;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var published = await PublishBatchAsync(stoppingToken);
                if (published == 0) await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Outbox publish batch failed");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private async Task<int> PublishBatchAsync(CancellationToken ct)
    {
        await using var scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = DateTime.UtcNow;
        var pendingQuery = db.OutboxMessages.AsNoTracking().Where(message => message.PublishedAtUtc == null);
        var pendingCount = await pendingQuery.LongCountAsync(ct);
        var oldestPendingAtUtc = await pendingQuery.Select(message => (DateTime?)message.OccurredAtUtc)
            .MinAsync(ct);
        MessagingMetrics.SetOutboxBacklog(pendingCount,
            oldestPendingAtUtc.HasValue ? Math.Max(0, (now - oldestPendingAtUtc.Value).TotalSeconds) : 0);
        var messages = await db.OutboxMessages.FromSqlInterpolated($"""
            UPDATE "OutboxMessages"
            SET "LockOwner" = {_workerId}, "LockedUntilUtc" = {now.AddMinutes(1)}
            WHERE "Id" IN (
                SELECT "Id" FROM "OutboxMessages"
                WHERE "PublishedAtUtc" IS NULL
                  AND ("NextAttemptAtUtc" IS NULL OR "NextAttemptAtUtc" <= {now})
                  AND ("LockedUntilUtc" IS NULL OR "LockedUntilUtc" < {now})
                ORDER BY "OccurredAtUtc"
                FOR UPDATE SKIP LOCKED
                LIMIT 50)
            RETURNING *
            """).ToListAsync(ct);
        await transaction.CommitAsync(ct);
        if (messages.Count == 0) return 0;

        var connection = await _connections.GetConnectionAsync(ct);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true, publisherConfirmationTrackingEnabled: true), ct);
        channel.BasicReturnAsync += (_, returned) =>
        {
            var messageId = returned.BasicProperties.MessageId;
            if (!string.IsNullOrWhiteSpace(messageId))
                _returnedMessages[messageId] = $"{returned.ReplyCode}:{returned.ReplyText}";
            return Task.CompletedTask;
        };
        await channel.ExchangeDeclareAsync(ExchangeName, ExchangeType.Topic, durable: true, cancellationToken: ct);

        foreach (var item in messages)
        {
            try
            {
                var properties = new BasicProperties { Persistent = true, MessageId = item.Id.ToString(), Type = item.EventType,
                    ContentType = "application/json", Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds()) };
                var messageId = item.Id.ToString();
                _returnedMessages.TryRemove(messageId, out _);
                await channel.BasicPublishAsync(ExchangeName, item.EventType, mandatory: true, properties,
                    Encoding.UTF8.GetBytes(item.Payload), cancellationToken: ct);
                if (_returnedMessages.TryRemove(messageId, out var returnReason))
                    throw new InvalidOperationException($"RabbitMQ returned the message: {returnReason}");
                item.PublishedAtUtc = DateTime.UtcNow;
                item.LastError = null;
                item.LockOwner = null;
                item.LockedUntilUtc = null;
                MessagingMetrics.Publish("published", item.EventType);
            }
            catch (Exception ex)
            {
                item.Attempts++;
                item.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(Math.Min(300, Math.Pow(2, Math.Min(item.Attempts, 8))));
                item.LastError = ex.GetType().Name;
                item.LockOwner = null;
                item.LockedUntilUtc = null;
                MessagingMetrics.Publish("failed", item.EventType);
                _logger.LogWarning(ex, "Outbox message {OutboxMessageId} publish failed (attempt {Attempt})", item.Id, item.Attempts);
            }
        }

        await db.SaveChangesAsync(ct);
        return messages.Count;
    }
}
