using UIAMovie.Application.DTOs;

namespace UIAMovie.Application.Interfaces.IServices;

public interface IPlaybackTelemetryService
{
    Task RecordDetailOpenedAsync(string contentType, Guid contentId, Guid? userId, string? guestId,
        CancellationToken cancellationToken = default);

    Task RecordPlaybackStartedAsync(string contentType, Guid contentId, Guid? userId, string? guestId,
        string? sourceSessionId, CancellationToken cancellationToken = default);

    Task RecordProgressAsync(string contentType, Guid contentId, Guid? userId, string? guestId,
        Guid sourceSessionId, int watchSeconds, int durationSeconds, CancellationToken cancellationToken = default);

    Task RecordCompletedAsync(string contentType, Guid contentId, Guid? userId, string? guestId,
        Guid sourceSessionId, int watchSeconds, int durationSeconds, CancellationToken cancellationToken = default);

    Task RecordPlaybackErrorAsync(string? contentType, Guid? contentId, string errorCode,
        string? device, string? browser, CancellationToken cancellationToken = default);

    Task<PlaybackTelemetryDashboardDTO> GetDashboardAsync(
        DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken = default);
}
