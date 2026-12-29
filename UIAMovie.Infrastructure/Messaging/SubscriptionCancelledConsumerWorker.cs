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
    private const string Exchange = "uiamovie.events";
    private const string Route = SubscriptionCancellationOutboxWriter.EventType;
    private const string Queue = "subscriptions-premium-cancelled-v1";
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
                await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);
                await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true,
                    cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false,
                    cancellationToken: stoppingToken);
                await channel.QueueBindAsync(Queue, Exchange, Route, cancellationToken: stoppingToken);
                await channel.BasicQosAsync(0, 8, false, stoppingToken);

                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    try
                    {
                        var id = Guid.Parse(delivery.BasicProperties.MessageId);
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
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "Subscription cancellation event failed; requeueing message {MessageId}",
                            delivery.BasicProperties.MessageId);
                        await channel.BasicNackAsync(delivery.DeliveryTag, false, true, stoppingToken);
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
}
