using Microsoft.EntityFrameworkCore;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces.IRepositories;
using UIAMovie.Domain.Entities;
using UIAMovie.Infrastructure.Data;

namespace UIAMovie.Infrastructure.Repositories;

public sealed class PlaybackTelemetryRepository : IPlaybackTelemetryRepository
{
    private readonly MovieDbContext _db;

    public PlaybackTelemetryRepository(MovieDbContext db) => _db = db;

    public Task AddAsync(PlaybackTelemetryEvent telemetryEvent, CancellationToken cancellationToken = default)
        => _db.PlaybackTelemetryEvents.AddAsync(telemetryEvent, cancellationToken).AsTask();

    public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        => _db.SaveChangesAsync(cancellationToken);

    public async Task<PlaybackTelemetryDashboardDTO> GetDashboardAsync(
        DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken = default)
    {
        var events = _db.PlaybackTelemetryEvents.AsNoTracking()
            .Where(e => e.OccurredAt >= fromUtc && e.OccurredAt < toUtcExclusive);

        var detailOpens = await events.CountAsync(e => e.EventType == "detail_opened", cancellationToken);
        var starts = await events.CountAsync(e => e.EventType == "playback_started", cancellationToken);
        var completed = await events.CountAsync(e => e.EventType == "playback_completed", cancellationToken);

        // watch_progress stores the cumulative server-confirmed total for a view session.
        // Take the maximum per source session so heartbeat rows are not double-counted.
        var watchBySession = await events
            .Where(e => e.EventType == "watch_progress" && e.SourceSessionId != null)
            .GroupBy(e => e.SourceSessionId)
            .Select(g => g.Max(e => e.WatchSeconds ?? 0))
            .ToListAsync(cancellationToken);

        var errorsByContent = await events
            .Where(e => e.EventType == "playback_error" && e.ErrorCode != null)
            .GroupBy(e => new { e.ContentType, e.ContentId, e.ErrorCode })
            .Select(g => new PlaybackErrorByContentDTO
            {
                ContentType = g.Key.ContentType,
                ContentId = g.Key.ContentId,
                ErrorCode = g.Key.ErrorCode!,
                Count = g.LongCount()
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.ContentType)
            .ThenBy(x => x.ContentId)
            .ToListAsync(cancellationToken);

        var errorsByDeviceBrowser = await events
            .Where(e => e.EventType == "playback_error" && e.ErrorCode != null)
            .GroupBy(e => new { e.ErrorCode, e.Device, e.Browser })
            .Select(g => new PlaybackErrorByDeviceBrowserDTO
            {
                ErrorCode = g.Key.ErrorCode!,
                Device = g.Key.Device ?? "unknown",
                Browser = g.Key.Browser ?? "unknown",
                Count = g.LongCount()
            })
            .OrderByDescending(x => x.Count)
            .ThenBy(x => x.ErrorCode)
            .ToListAsync(cancellationToken);

        return new PlaybackTelemetryDashboardDTO
        {
            FromUtc = fromUtc,
            ToUtcExclusive = toUtcExclusive,
            DetailOpens = detailOpens,
            PlaybackStarts = starts,
            Completed = completed,
            WatchSeconds = watchBySession.Sum(x => (long)x),
            StartRate = detailOpens == 0 ? 0 : Math.Round(starts * 100.0 / detailOpens, 2),
            CompletionRate = starts == 0 ? 0 : Math.Round(completed * 100.0 / starts, 2),
            ErrorsByContent = errorsByContent,
            ErrorsByDeviceBrowser = errorsByDeviceBrowser
        };
    }
}
