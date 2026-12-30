using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using UIAMovie.Application.DTOs;
using UIAMovie.Infrastructure.Data;
using UIAMovie.Infrastructure.Email;

namespace UIAMovie.Infrastructure.Messaging;

public sealed class SubscriptionCancelledConsumerWorker : BackgroundService
{
    private const string DeadLetterExchange = "uiamovie.events.dlx";
    private const string Exchange = "uiamovie.events";
    private const string Route = SubscriptionCancellationOutboxWriter.EventType;
    private const string Queue = "subscriptions-premium-cancelled-v1";
    private const int MaxRetries = 3;
    private static readonly int[] RetryDelaysMilliseconds = [5000, 15000, 45000];
    private readonly IServiceScopeFactory _scopes;
    private readonly RabbitMqConnectionProvider _connections;
    private readonly ILogger<SubscriptionCancelledConsumerWorker> _logger;

    public SubscriptionCancelledConsumerWorker(IServiceScopeFactory scopes, RabbitMqConnectionProvider connections,
        ILogger<SubscriptionCancelledConsumerWorker> logger)
    {
        _scopes = scopes;
        _connections = connections;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var connection = await _connections.GetConnectionAsync(stoppingToken);
                await using var channel = await connection.CreateChannelAsync(
                    new CreateChannelOptions(publisherConfirmationsEnabled: true,
                        publisherConfirmationTrackingEnabled: true, consumerDispatchConcurrency: 1), stoppingToken);
                await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true,
                    cancellationToken: stoppingToken);
                await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Topic, durable: true,
                    cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync($"{Queue}.dlq", durable: true, exclusive: false, autoDelete: false,
                    cancellationToken: stoppingToken);
                await channel.QueueBindAsync($"{Queue}.dlq", DeadLetterExchange, Route, cancellationToken: stoppingToken);
                for (var retry = 1; retry <= MaxRetries; retry++)
                    await channel.QueueDeclareAsync($"{Queue}.retry.{retry}", durable: true, exclusive: false, autoDelete: false,
                        arguments: new Dictionary<string, object?>
                        {
                            ["x-message-ttl"] = RetryDelaysMilliseconds[retry - 1],
                            ["x-dead-letter-exchange"] = Exchange,
                            ["x-dead-letter-routing-key"] = Route
                        }, cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
                    cancellationToken: stoppingToken);
                await channel.QueueBindAsync(Queue, Exchange, Route, cancellationToken: stoppingToken);
                await channel.BasicQosAsync(0, 8, false, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    try
                    {
                        if (!Guid.TryParse(delivery.BasicProperties.MessageId, out var id))
                            throw new JsonException("Subscription cancellation event has an invalid message id.");
                        var evt = JsonSerializer.Deserialize<SubscriptionCancellationOutboxWriter.SubscriptionCancelledEvent>(
                            delivery.Body.Span) ?? throw new JsonException();
                        if (delivery.BasicProperties.Type != Route || evt.EventId != id
                            || string.IsNullOrWhiteSpace(evt.Email.ToEmail))
                            throw new JsonException("Invalid subscription cancellation event.");

                        await using var scope = _scopes.CreateAsyncScope();
                        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
                        await db.Database.ExecuteSqlInterpolatedAsync($"""
                            INSERT INTO "EmailDeliveryJobs" ("Id", "EventId", "EventType", "Payload", "Status", "CreatedAtUtc", "Attempts")
                            VALUES ({Guid.NewGuid()}, {id}, {Route}, {JsonSerializer.Serialize(evt.Email)}, {"pending"}, {DateTime.UtcNow}, 0)
                            ON CONFLICT ("EventId") DO NOTHING
                            """, stoppingToken);
                        await channel.BasicAckAsync(delivery.DeliveryTag, false, stoppingToken);
                        MessagingMetrics.Consumer("processed", Route);
                    }
                    catch (Exception ex) when (ex is JsonException or FormatException or ArgumentNullException)
                    {
                        await DeadLetterAsync(channel, delivery, stoppingToken);
                        MessagingMetrics.Consumer("dead_lettered", Route);
                        _logger.LogWarning(ex, "Invalid subscription cancellation event moved to DLQ; message {MessageId}",
                            delivery.BasicProperties.MessageId);
                    }
                    catch (Exception ex)
                    {
                        var retry = ReadRetryCount(delivery.BasicProperties.Headers);
                        if (retry >= MaxRetries)
                        {
                            await DeadLetterAsync(channel, delivery, stoppingToken);
                            MessagingMetrics.Consumer("dead_lettered", Route);
                            _logger.LogError(ex, "Subscription cancellation event exhausted retries and moved to DLQ; message {MessageId}",
                                delivery.BasicProperties.MessageId);
                            return;
                        }
                        try
                        {
                            var properties = new BasicProperties
                            {
                                Persistent = true, MessageId = delivery.BasicProperties.MessageId, Type = Route,
                                ContentType = "application/json",
                                Headers = delivery.BasicProperties.Headers is null
                                    ? new Dictionary<string, object?>()
                                    : new Dictionary<string, object?>(delivery.BasicProperties.Headers)
                            };
                            properties.Headers["x-retry-count"] = retry + 1;
                            await channel.BasicPublishAsync(string.Empty, $"{Queue}.retry.{retry + 1}", true,
                                properties, delivery.Body, stoppingToken);
                            await channel.BasicAckAsync(delivery.DeliveryTag, false, stoppingToken);
                            MessagingMetrics.Consumer("retry_scheduled", Route);
                        }
                        catch (Exception publishException)
                        {
                            _logger.LogError(publishException, "Could not schedule subscription cancellation retry; requeueing message {MessageId}",
                                delivery.BasicProperties.MessageId);
                            await channel.BasicNackAsync(delivery.DeliveryTag, false, true, stoppingToken);
                        }
                    }
                };

                await channel.BasicConsumeAsync(Queue, false, consumer, stoppingToken);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Subscription cancellation consumer stopped; reconnecting");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private static int ReadRetryCount(IDictionary<string, object?>? headers) =>
        headers is not null && headers.TryGetValue("x-retry-count", out var value)
            ? value switch { byte count => count, sbyte count => count, short count => count, int count => count,
                long count when count is >= 0 and <= int.MaxValue => (int)count, _ => MaxRetries }
            : 0;

    private static async Task DeadLetterAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        var properties = new BasicProperties
        {
            Persistent = true, MessageId = delivery.BasicProperties.MessageId, Type = Route,
            ContentType = delivery.BasicProperties.ContentType ?? "application/json"
        };
        await channel.BasicPublishAsync(DeadLetterExchange, Route, true, properties, delivery.Body, ct);
        await channel.BasicAckAsync(delivery.DeliveryTag, false, ct);
    }
}
