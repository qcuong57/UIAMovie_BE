using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UIAMovie.Application.DTOs;
using UIAMovie.Infrastructure.Data;

namespace UIAMovie.Infrastructure.Email;

public sealed class PaymentReceiptDeliveryWorker : BackgroundService
{
    private const int MaxAttempts = 5;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<PaymentReceiptDeliveryWorker> _logger;

    public PaymentReceiptDeliveryWorker(IServiceScopeFactory scopes, ILogger<PaymentReceiptDeliveryWorker> logger)
    { _scopes = scopes; _logger = logger; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await DeliverOneAsync(stoppingToken)) await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            { _logger.LogError(ex, "Payment receipt delivery worker failed"); await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
        }
    }

    private async Task<bool> DeliverOneAsync(CancellationToken ct)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = DateTime.UtcNow;
        var jobs = await db.EmailDeliveryJobs.FromSqlInterpolated($"""
            UPDATE "EmailDeliveryJobs" SET "Status" = {"processing"}, "LockedUntilUtc" = {now.AddMinutes(2)}
            WHERE "Id" = (SELECT "Id" FROM "EmailDeliveryJobs"
                WHERE ("Status" = {"pending"} AND ("NextAttemptAtUtc" IS NULL OR "NextAttemptAtUtc" <= {now}))
                   OR ("Status" = {"processing"} AND "LockedUntilUtc" < {now})
                ORDER BY "CreatedAtUtc" FOR UPDATE SKIP LOCKED LIMIT 1)
            RETURNING *
            """).ToListAsync(ct);
        await tx.CommitAsync(ct);
        var job = jobs.FirstOrDefault();
        if (job is null) return false;
        try
        {
            switch (job.EventType)
            {
                case "payments.payment-confirmed.v1":
                {
                    var receipt = JsonSerializer.Deserialize<PaymentReceiptEmailModel>(job.Payload)
                        ?? throw new JsonException("Invalid payment receipt job payload.");
                    var email = scope.ServiceProvider.GetRequiredService<PaymentReceiptEmailSender>();
                    await email.SendAsync(receipt, job.EventId, ct);
                    break;
                }
                case SubscriptionCancellationOutboxWriter.EventType:
                {
                    var cancellation = JsonSerializer.Deserialize<SubscriptionCancellationEmailModel>(job.Payload)
                        ?? throw new JsonException("Invalid subscription cancellation job payload.");
                    var email = scope.ServiceProvider.GetRequiredService<SubscriptionCancellationEmailSender>();
                    await email.SendAsync(cancellation, job.EventId, ct);
                    break;
                }
                default:
                    throw new JsonException("Unsupported email delivery job type.");
            }

            job.Status = "sent";
            job.SentAtUtc = DateTime.UtcNow;
            job.LockedUntilUtc = null;
            job.LastError = null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            job.Attempts++;
            job.LockedUntilUtc = null;
            job.LastError = ex is EmailProviderException providerException
                ? providerException.FailureCode
                : ex.GetType().Name;
            if (ex is EmailProviderException { IsTransient: false } || job.Attempts >= MaxAttempts) job.Status = "dead";
            else
            {
                job.Status = "pending";
                job.NextAttemptAtUtc = DateTime.UtcNow.AddSeconds(Math.Min(300, 5 * Math.Pow(2, job.Attempts - 1)));
            }
            _logger.LogWarning(ex, "Payment receipt delivery failed for event {EventId}, attempt {Attempt}/{Max}", job.EventId, job.Attempts, MaxAttempts);
        }
        await db.SaveChangesAsync(ct);
        return true;
    }
}
