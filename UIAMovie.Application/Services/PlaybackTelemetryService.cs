using System.Security.Cryptography;
using System.Text;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces.IRepositories;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Domain.Entities;

namespace UIAMovie.Application.Services;

public sealed class PlaybackTelemetryService : IPlaybackTelemetryService
{
    private readonly IPlaybackTelemetryRepository _repository;

    public PlaybackTelemetryService(IPlaybackTelemetryRepository repository)
        => _repository = repository;

    public Task RecordDetailOpenedAsync(string contentType, Guid contentId, Guid? userId, string? guestId,
        CancellationToken cancellationToken = default)
        => AddAsync("detail_opened", contentType, contentId, userId, guestId, null, null, null,
            cancellationToken: cancellationToken);

    public Task RecordPlaybackStartedAsync(string contentType, Guid contentId, Guid? userId, string? guestId,
        string? sourceSessionId, CancellationToken cancellationToken = default)
        => AddAsync("playback_started", contentType, contentId, userId, guestId, sourceSessionId, null, null,
            eventKey: string.IsNullOrWhiteSpace(sourceSessionId) ? null : $"playback_started:{sourceSessionId}",
            cancellationToken: cancellationToken);

    public Task RecordProgressAsync(string contentType, Guid contentId, Guid? userId, string? guestId,
        Guid sourceSessionId, int watchSeconds, int durationSeconds, CancellationToken cancellationToken = default)
        => AddAsync("watch_progress", contentType, contentId, userId, guestId, sourceSessionId.ToString("N"),
            Math.Clamp(watchSeconds, 0, 7 * 24 * 60 * 60), Math.Clamp(durationSeconds, 1, 7 * 24 * 60 * 60),
            cancellationToken: cancellationToken);

    public Task RecordCompletedAsync(string contentType, Guid contentId, Guid? userId, string? guestId,
        Guid sourceSessionId, int watchSeconds, int durationSeconds, CancellationToken cancellationToken = default)
        => AddAsync("playback_completed", contentType, contentId, userId, guestId, sourceSessionId.ToString("N"),
            Math.Clamp(watchSeconds, 0, 7 * 24 * 60 * 60), Math.Clamp(durationSeconds, 1, 7 * 24 * 60 * 60),
            eventKey: $"playback_completed:{sourceSessionId:N}", cancellationToken: cancellationToken);

    public Task RecordPlaybackErrorAsync(string? contentType, Guid? contentId, string errorCode,
        string? device, string? browser, CancellationToken cancellationToken = default)
        => AddAsync("playback_error", contentType ?? "unknown", contentId, null, null, null, null, null,
            errorCode, device, browser, cancellationToken: cancellationToken);

    public Task<PlaybackTelemetryDashboardDTO> GetDashboardAsync(
        DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken = default)
        => _repository.GetDashboardAsync(fromUtc, toUtcExclusive, cancellationToken);

    private async Task AddAsync(string eventType, string contentType, Guid? contentId, Guid? userId, string? guestId,
        string? sourceSessionId, int? watchSeconds, int? durationSeconds, string? errorCode = null,
        string? device = null, string? browser = null, string? eventKey = null,
        CancellationToken cancellationToken = default)
    {
        var entity = new PlaybackTelemetryEvent
        {
            EventType = eventType,
            ContentType = contentType,
            ContentId = contentId,
            AnonymousHash = HashIdentity(userId, guestId),
            SourceSessionId = sourceSessionId,
            EventKey = eventKey,
            ErrorCode = errorCode,
            Device = device,
            Browser = browser,
            WatchSeconds = watchSeconds,
            DurationSeconds = durationSeconds,
            OccurredAt = DateTime.UtcNow
        };

        await _repository.AddAsync(entity, cancellationToken);
        try
        {
            await _repository.SaveChangesAsync(cancellationToken);
        }
        catch (Exception) when (eventKey is not null)
        {
            // A duplicate completion is harmless and must not break playback.
        }
    }

    private static string? HashIdentity(Guid? userId, string? guestId)
    {
        var identity = userId.HasValue ? $"user:{userId:N}" :
            string.IsNullOrWhiteSpace(guestId) ? null : $"guest:{guestId.Trim()}";
        if (identity is null) return null;
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(identity));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
