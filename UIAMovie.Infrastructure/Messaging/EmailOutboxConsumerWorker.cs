using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using UIAMovie.Application.Interfaces;
using UIAMovie.Infrastructure.Email;

namespace UIAMovie.Infrastructure.Messaging;

public sealed class EmailOutboxConsumerWorker : BackgroundService
{
    private const string Exchange = "uiamovie.events";
    private const string Route = "email.otp-requested.v1";
    private const string Queue = "email-otp-requested-v1";
    private const string DeadLetterExchange = "uiamovie.events.dlx";
    private const int MaxRetries = 3;
    private static readonly int[] RetryTtl = [5000, 15000, 45000];
    private readonly IServiceScopeFactory _scopes;
    private readonly RabbitMqConnectionProvider _connections;
    private readonly IDataProtector _protector;
    private readonly ILogger<EmailOutboxConsumerWorker> _logger;

    public EmailOutboxConsumerWorker(IServiceScopeFactory scopes, RabbitMqConnectionProvider connections,
        IDataProtectionProvider protection, ILogger<EmailOutboxConsumerWorker> logger)
    {
        _scopes = scopes;
        _connections = connections;
        _protector = protection.CreateProtector("UIAMovie.EmailOtp.v1");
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
                await channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync(Queue, durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);
                await channel.QueueBindAsync(Queue, Exchange, Route, cancellationToken: stoppingToken);
                await channel.ExchangeDeclareAsync(DeadLetterExchange, ExchangeType.Topic, durable: true, cancellationToken: stoppingToken);
                await channel.QueueDeclareAsync("email-otp-requested-v1.dlq", durable: true, exclusive: false, autoDelete: false, cancellationToken: stoppingToken);
                await channel.QueueBindAsync("email-otp-requested-v1.dlq", DeadLetterExchange, Route, cancellationToken: stoppingToken);
                for (var retry = 1; retry <= MaxRetries; retry++)
                    await channel.QueueDeclareAsync($"email-otp-requested-v1.retry.{retry}", durable: true, exclusive: false, autoDelete: false,
                        arguments: new Dictionary<string, object?> { ["x-message-ttl"] = RetryTtl[retry - 1], ["x-dead-letter-exchange"] = Exchange, ["x-dead-letter-routing-key"] = Route }, cancellationToken: stoppingToken);
                await channel.BasicQosAsync(0, 1, false, stoppingToken);
                var consumer = new AsyncEventingBasicConsumer(channel);
                consumer.ReceivedAsync += async (_, delivery) =>
                {
                    try
                    {
                        var msg = JsonSerializer.Deserialize<EmailOutboxQueue.EmailOtpMessage>(delivery.Body.Span)
                            ?? throw new JsonException();
                        if (!Guid.TryParse(delivery.BasicProperties.MessageId, out var brokerId) || brokerId != msg.EventId)
                            throw new JsonException("Email event id does not match the broker message id.");
                        if (msg.ExpiresAtUtc.Kind != DateTimeKind.Utc || msg.ExpiresAtUtc <= DateTime.UtcNow)
                        {
                            await DeadLetterAsync(channel, delivery, stoppingToken);
                            return;
                        }
                        var otp = _protector.Unprotect(msg.ProtectedOtp);
                        await using var scope = _scopes.CreateAsyncScope();
                        var email = scope.ServiceProvider.GetRequiredService<IEmailService>();
                        switch (msg.Kind)
                        {
                            case "register": await email.SendRegisterOtpEmailAsync(msg.Email, otp, msg.EventId, stoppingToken); break;
                            case "reset": await email.SendResetPasswordEmailAsync(msg.Email, otp, msg.EventId, stoppingToken); break;
                            case "otp": await email.SendOtpEmailAsync(msg.Email, otp, msg.EventId, stoppingToken); break;
                            default: throw new JsonException();
                        }
                        await channel.BasicAckAsync(delivery.DeliveryTag, false, stoppingToken);
                    }
                    catch (Exception ex)
                    {
                        var count = ReadRetryCount(delivery.BasicProperties.Headers);
                        if (ex is EmailProviderException { IsTransient: false } || count >= MaxRetries)
                        {
                            var deadProps = new BasicProperties { Persistent = true, MessageId = delivery.BasicProperties.MessageId, Type = Route, ContentType = "application/json" };
                            await channel.BasicPublishAsync(DeadLetterExchange, Route, true, deadProps, delivery.Body, stoppingToken);
                            await channel.BasicAckAsync(delivery.DeliveryTag, false, stoppingToken);
                            _logger.LogError(ex, "Email event exhausted retries and moved to DLQ; message {MessageId}", delivery.BasicProperties.MessageId);
                        }
                        else
                        {
                            var props = new BasicProperties { Persistent = true, MessageId = delivery.BasicProperties.MessageId, Type = Route, ContentType = "application/json", Headers = new Dictionary<string, object?>(delivery.BasicProperties.Headers ?? new Dictionary<string, object?>()) };
                            props.Headers["x-retry-count"] = count + 1;
                            await channel.BasicPublishAsync(string.Empty, $"email-otp-requested-v1.retry.{count + 1}", true, props, delivery.Body, stoppingToken);
                            await channel.BasicAckAsync(delivery.DeliveryTag, false, stoppingToken);
                            _logger.LogWarning(ex, "Email event scheduled for retry {Attempt}/{Max}; message {MessageId}", count + 1, MaxRetries, delivery.BasicProperties.MessageId);
                        }
                    }
                };
                await channel.BasicConsumeAsync(Queue, false, consumer, stoppingToken);
                await Task.Delay(Timeout.Infinite, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Email consumer stopped; reconnecting");
                await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken);
            }
        }
    }

    private static int ReadRetryCount(IDictionary<string, object?>? headers) =>
        headers is not null && headers.TryGetValue("x-retry-count", out var value)
            ? value switch { byte count => count, sbyte count => count, short count => count, int count => count, long count when count is >= 0 and <= int.MaxValue => (int)count, _ => MaxRetries }
            : 0;

    private static async Task DeadLetterAsync(IChannel channel, BasicDeliverEventArgs delivery, CancellationToken ct)
    {
        var properties = new BasicProperties
        {
            Persistent = true,
            MessageId = delivery.BasicProperties.MessageId,
            Type = Route,
            ContentType = "application/json"
        };
        await channel.BasicPublishAsync(DeadLetterExchange, Route, mandatory: true, properties, delivery.Body, ct);
        await channel.BasicAckAsync(delivery.DeliveryTag, multiple: false, ct);
    }
}
