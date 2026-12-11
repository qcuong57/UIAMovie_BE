using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces.IRepositories;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Application.Services;
using UIAMovie.API.Controllers;
using UIAMovie.Domain.Constants;
using UIAMovie.Domain.Entities;

namespace UIAMovie.Tests;

public class PlaybackTelemetryTests
{
    [Test]
    public void CompletedEventUsesStableKeyAndDoesNotThrowWhenDuplicateSaveFails()
    {
        var repository = new FakePlaybackTelemetryRepository
        {
            ThrowOnSave = true
        };
        var service = new PlaybackTelemetryService(repository);
        var sessionId = Guid.NewGuid();

        Assert.DoesNotThrowAsync(() => service.RecordCompletedAsync(
            "movie", Guid.NewGuid(), null, "guest-id", sessionId, 900, 1000));

        Assert.That(repository.Added, Has.Count.EqualTo(1));
        Assert.That(repository.Added[0].EventType, Is.EqualTo("playback_completed"));
        Assert.That(repository.Added[0].EventKey, Is.EqualTo($"playback_completed:{sessionId:N}"));
        Assert.That(repository.Added[0].AnonymousHash, Is.Not.EqualTo("guest-id"));
    }

    [Test]
    public async Task DashboardControllerRejectsInvalidOrOverlongRanges()
    {
        var service = new FakePlaybackTelemetryService();
        var controller = new PlaybackTelemetryDashboardController(service);

        var result = await controller.GetPlaybackDashboard(
            new DateTime(2026, 1, 1), new DateTime(2026, 2, 2), CancellationToken.None);

        Assert.That(result, Is.TypeOf<BadRequestObjectResult>());
        Assert.That(service.Calls, Is.EqualTo(0));
    }

    [Test]
    public void DashboardControllerRequiresAdminRole()
    {
        var attribute = (AuthorizeAttribute?)Attribute.GetCustomAttribute(
            typeof(PlaybackTelemetryDashboardController), typeof(AuthorizeAttribute));

        Assert.That(attribute, Is.Not.Null);
        Assert.That(attribute!.Roles, Is.EqualTo(Roles.Admin));
    }

    [Test]
    public async Task DashboardControllerConvertsUnspecifiedVietnamTimeToUtc()
    {
        var service = new FakePlaybackTelemetryService();
        var controller = new PlaybackTelemetryDashboardController(service);

        await controller.GetPlaybackDashboard(
            new DateTime(2026, 12, 1, 0, 0, 0),
            new DateTime(2026, 12, 2, 0, 0, 0),
            CancellationToken.None);

        Assert.That(service.FromUtc, Is.EqualTo(new DateTime(2026, 11, 30, 17, 0, 0, DateTimeKind.Utc)));
        Assert.That(service.ToUtc, Is.EqualTo(new DateTime(2026, 12, 1, 17, 0, 0, DateTimeKind.Utc)));
    }

    [Test]
    public async Task DashboardControllerReturnsEmptyDashboardWithoutInventingValues()
    {
        var service = new FakePlaybackTelemetryService
        {
            Result = new PlaybackTelemetryDashboardDTO()
        };
        var controller = new PlaybackTelemetryDashboardController(service);

        var result = await controller.GetPlaybackDashboard(null, null, CancellationToken.None);
        var ok = result as OkObjectResult;
        var dashboard = ok?.Value as PlaybackTelemetryDashboardDTO;

        Assert.That(ok, Is.Not.Null);
        Assert.That(dashboard, Is.Not.Null);
        Assert.That(dashboard!.DetailOpens, Is.EqualTo(0));
        Assert.That(dashboard.PlaybackStarts, Is.EqualTo(0));
        Assert.That(dashboard.Completed, Is.EqualTo(0));
        Assert.That(dashboard.ErrorsByContent, Is.Empty);
        Assert.That(dashboard.ErrorsByDeviceBrowser, Is.Empty);
    }

    private sealed class FakePlaybackTelemetryRepository : IPlaybackTelemetryRepository
    {
        public List<PlaybackTelemetryEvent> Added { get; } = new();
        public bool ThrowOnSave { get; init; }

        public Task AddAsync(PlaybackTelemetryEvent telemetryEvent, CancellationToken cancellationToken = default)
        {
            Added.Add(telemetryEvent);
            return Task.CompletedTask;
        }

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
            => ThrowOnSave ? Task.FromException(new InvalidOperationException("duplicate")) : Task.CompletedTask;

        public Task<PlaybackTelemetryDashboardDTO> GetDashboardAsync(
            DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken = default)
            => Task.FromResult(new PlaybackTelemetryDashboardDTO());
    }

    private sealed class FakePlaybackTelemetryService : IPlaybackTelemetryService
    {
        public int Calls { get; private set; }
        public DateTime FromUtc { get; private set; }
        public DateTime ToUtc { get; private set; }
        public PlaybackTelemetryDashboardDTO Result { get; init; } = new();

        public Task RecordDetailOpenedAsync(string contentType, Guid contentId, Guid? userId, string? guestId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RecordPlaybackStartedAsync(string contentType, Guid contentId, Guid? userId, string? guestId, string? sourceSessionId, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RecordProgressAsync(string contentType, Guid contentId, Guid? userId, string? guestId, Guid sourceSessionId, int watchSeconds, int durationSeconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RecordCompletedAsync(string contentType, Guid contentId, Guid? userId, string? guestId, Guid sourceSessionId, int watchSeconds, int durationSeconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task RecordPlaybackErrorAsync(string? contentType, Guid? contentId, string errorCode, string? device, string? browser, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task<PlaybackTelemetryDashboardDTO> GetDashboardAsync(DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken = default)
        {
            Calls++;
            FromUtc = fromUtc;
            ToUtc = toUtcExclusive;
            return Task.FromResult(Result);
        }
    }
}
