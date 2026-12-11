using UIAMovie.Application.DTOs;
using UIAMovie.Domain.Entities;

namespace UIAMovie.Application.Interfaces.IRepositories;

public interface IPlaybackTelemetryRepository
{
    Task AddAsync(PlaybackTelemetryEvent telemetryEvent, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<PlaybackTelemetryDashboardDTO> GetDashboardAsync(
        DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken = default);
}
