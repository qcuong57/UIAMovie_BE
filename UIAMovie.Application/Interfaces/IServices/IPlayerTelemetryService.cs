using UIAMovie.Application.DTOs;

namespace UIAMovie.Application.Interfaces.IServices;

public interface IPlayerTelemetryService
{
    void RecordSession(PlayerSessionDTO session);
    void RecordVital(WebVitalDTO vital);
    Task<IReadOnlyList<PlayerTelemetryBucketDTO>> GetAsync(DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken = default);
}
