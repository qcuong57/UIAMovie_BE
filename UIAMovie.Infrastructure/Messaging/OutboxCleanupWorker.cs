using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using UIAMovie.Infrastructure.Data;

namespace UIAMovie.Infrastructure.Messaging;

public sealed class OutboxCleanupWorker : BackgroundService
{
    private static readonly TimeSpan InitialDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    private static readonly TimeSpan Retention = TimeSpan.FromDays(30);
    private const int BatchSize = 1000;
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<OutboxCleanupWorker> _logger;

    public OutboxCleanupWorker(IServiceScopeFactory scopes, ILogger<OutboxCleanupWorker> logger)
    {
        _scopes = scopes;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try { await Task.Delay(InitialDelay, stoppingToken); }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                var cutoff = DateTime.UtcNow - Retention;
                var totalDeleted = 0;
                while (!stoppingToken.IsCancellationRequested)
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var db = scope.ServiceProvider.GetRequiredService<MovieDbContext>();
                    var deleted = await db.OutboxMessages
                        .Where(message => message.PublishedAtUtc != null && message.PublishedAtUtc < cutoff)
                        .OrderBy(message => message.PublishedAtUtc)
                        .Take(BatchSize)
                        .ExecuteDeleteAsync(stoppingToken);
                    totalDeleted += deleted;
                    if (deleted < BatchSize) break;
                }

                if (totalDeleted > 0)
                    _logger.LogInformation("Removed {Count} published Outbox messages older than {RetentionDays} days",
                        totalDeleted, Retention.TotalDays);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Outbox cleanup failed; it will retry at the next interval");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
