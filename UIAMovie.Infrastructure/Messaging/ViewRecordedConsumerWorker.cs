using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using UIAMovie.Application.Events;
using UIAMovie.Infrastructure.Data;

namespace UIAMovie.Infrastructure.Messaging;

public sealed class ViewRecordedConsumerWorker : BackgroundService
{
    private const string ExchangeName = "uiamovie.events";
    private const string DeadLetterExchange = "uiamovie.events.dlx";
    private const string QueueName = "catalog-view-recorded-v1";
    private const string DeadLetterQueueName = "catalog-view-recorded-v1.dlq";
    private const string EventType = "catalog.view-recorded.v1";
    private const int MaxRetries = 3;
    private static readonly int[] RetryDelaysMilliseconds = [5000, 15000, 45000];
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RabbitMqConnectionProvider _connections;
    private readonly ILogger<ViewRecordedConsumerWorker> _logger;

    public ViewRecordedConsumerWorker(IServiceScopeFactory scopeFactory, RabbitMqConnectionProvider connections,
        ILogger<ViewRecordedConsumerWorker> logger)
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
                await RunConsumerAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "View event consumer stopped; reconnecting");
                try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            }
        }
    }

    private async Task RunConsumerAsync(CancellationToken stoppingToken)
    {
        var connection = await _connections.GetConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(
            new CreateChannelOptions(publisherConfirmationsEnabled: true,
                publisherConfirmationTrackingEnabled: true, consumerDispatchConcurrency: 1), stoppingToken);
        await channel.ExchangeDeclareAsync(ExchangeName, ExchangeType.Topic, durable: true, cancellationToken: stoppingToken);
        await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Topic, durable: true, cancellationToken: stoppingToken);
        await channel.QueueDeclareAsync(DeadLetterQueueName, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: stoppingToken);
        await channel.QueueBindAsync(DeadLetterQueueName, DeadLetterExchange, EventType, cancellationToken: stoppingToken);

        for (var retry = 1; retry <= MaxRetries; retry++)
        {
            var retryQueue = GetRetryQueueName(retry);
            var retryArgs = new Dictionary<string, object?>
            {
                ["x-message-ttl"] = RetryDelaysMilliseconds[retry - 1],
                ["x-dead-letter-exchange"] = ExchangeName,
                ["x-dead-letter-routing-key"] = EventType
            };
            await channel.QueueDeclareAsync(retryQueue, durable: true, exclusive: false, autoDelete: false,
                arguments: retryArgs, cancellationToken: stoppingToken);
        }

        await channel.QueueDeclareAsync(QueueName, durable: true, exclusive: false, autoDelete: false,
            cancellationToken: stoppingToken);
        await channel.QueueBindAsync(QueueName, ExchangeName, EventType, cancellationToken: stoppingToken);
        await channel.BasicQosAsync(0, 16, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, delivery) =>
        {
            try
            {
                if (!Guid.TryParse(delivery.BasicProperties.MessageId, out var messageId))
                    throw new JsonException("View event has an invalid message id.");
                var viewEvent = JsonSerializer.Deserialize<ViewRecordedEvent>(delivery.Body.Span, JsonOptions);
                if (delivery.BasicProperties.Type != EventType || viewEvent is null || viewEvent.EventId != messageId ||
                    viewEvent.ContentId == Guid.Empty || viewEvent.ContentType is not ("movie" or "tvshow") ||
                    viewEvent.ViewDate == default || viewEvent.OccurredAtUtc == default ||
                    viewEvent.OccurredAtUtc.Kind != DateTimeKind.Utc)
                {
                    await DeadLetterAsync(channel, delivery, stoppingToken);
                    return;
                }

                await using var scope = _scopeFactory.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
                var inserted = await db.Database.ExecuteSqlInterpolatedAsync($"""
                    INSERT INTO "ProcessedViewEvents" ("Id", "ContentType", "ContentId", "ViewDate", "OccurredAtUtc")
                    VALUES ({viewEvent.EventId}, {viewEvent.ContentType}, {viewEvent.ContentId}, {viewEvent.ViewDate}, {viewEvent.OccurredAtUtc})
                    ON CONFLICT ("Id") DO NOTHING
                    """, stoppingToken);

                await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                MessagingMetrics.Consumer("processed", EventType);
                _logger.LogInformation("Processed view event {EventId}; inserted={Inserted}", viewEvent.EventId, inserted == 1);
            }
            catch (Exception ex) when (ex is JsonException or FormatException or ArgumentNullException)
            {
                _logger.LogWarning(ex, "Invalid view event payload; dead-lettering message {MessageId}", delivery.BasicProperties.MessageId);
                await DeadLetterAsync(channel, delivery, stoppingToken);
                MessagingMetrics.Consumer("dead_lettered", EventType);
            }
            catch (Exception ex)
            {
                var retryCount = GetRetryCount(delivery.BasicProperties.Headers);
                if (retryCount >= MaxRetries)
                {
                    _logger.LogError(ex, "View event processing exhausted retries; dead-lettering message {MessageId}", delivery.BasicProperties.MessageId);
                    await DeadLetterAsync(channel, delivery, stoppingToken);
                    MessagingMetrics.Consumer("dead_lettered", EventType);
                    return;
                }

                try
                {
                    var properties = CopyProperties(delivery.BasicProperties);
                    properties.Headers ??= new Dictionary<string, object?>();
                    properties.Headers["x-retry-count"] = retryCount + 1;
                    await channel.BasicPublishAsync(string.Empty, GetRetryQueueName(retryCount + 1), mandatory: true,
                        properties, delivery.Body, cancellationToken: stoppingToken);
                    await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, stoppingToken);
                    MessagingMetrics.Consumer("retry_scheduled", EventType);
                    _logger.LogWarning(ex, "View event scheduled for retry {Retry}/{MaxRetries}; message {MessageId}",
                        retryCount + 1, MaxRetries, delivery.BasicProperties.MessageId);
                }
                catch (Exception publishException)
                {
                    _logger.LogError(publishException, "Could not schedule view event retry; requeueing message {MessageId}",
                        delivery.BasicProperties.MessageId);
                    await channel.BasicNackAsync(delivery.DeliveryTag, multiple: false, requeue: true, stoppingToken);
                }
            }
        };

        await channel.BasicConsumeAsync(QueueName, autoAck: false, consumer, stoppingToken);
        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private static async Task DeadLetterAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        var props = CopyProperties(delivery.BasicProperties);
        await channel.BasicPublishAsync(DeadLetterExchange, EventType, mandatory: true, props, delivery.Body, ct);
        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
    }

    private static string GetRetryQueueName(int retry) => $"{QueueName}.retry.{retry}";

    private static int GetRetryCount(IDictionary<string, object?>? headers)
    {
        if (headers is null || !headers.TryGetValue("x-retry-count", out var value)) return 0;
        return value switch
        {
            byte b => b,
            sbyte b => b,
            short s => s,
            int i => i,
            long l when l is >= 0 and <= int.MaxValue => (int)l,
            _ => MaxRetries
        };
    }

    private static BasicProperties CopyProperties(IReadOnlyBasicProperties source) => new()
    {
        Persistent = true,
        MessageId = source.MessageId,
        Type = source.Type,
        ContentType = source.ContentType,
        Headers = source.Headers is null ? new Dictionary<string, object?>() : new Dictionary<string, object?>(source.Headers)
    };
}
