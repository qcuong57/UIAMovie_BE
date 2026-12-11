using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Application.Services;
using UIAMovie.Domain.Constants;

namespace UIAMovie.API.Controllers;

[ApiController]
[Route("api/admin/telemetry")]
[Authorize(Roles = Roles.Admin)]
public sealed class PlaybackTelemetryDashboardController : ControllerBase
{
    private readonly IPlaybackTelemetryService _telemetry;

    public PlaybackTelemetryDashboardController(IPlaybackTelemetryService telemetry)
        => _telemetry = telemetry;

    /// <summary>Server-confirmed playback funnel and persisted player errors. Dates are UTC; unspecified values are Vietnam time.</summary>
    [HttpGet("playback")]
    public async Task<IActionResult> GetPlaybackDashboard(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken)
    {
        var toUtc = ToUtc(to) ?? DateTime.UtcNow;
        var fromUtc = ToUtc(from) ?? toUtc.AddHours(-24);
        if (fromUtc >= toUtc || toUtc - fromUtc > TimeSpan.FromDays(31))
            return BadRequest(new { message = "Khoảng thời gian không hợp lệ hoặc vượt quá 31 ngày." });

        return Ok(await _telemetry.GetDashboardAsync(fromUtc, toUtc, cancellationToken));
    }

    private static DateTime? ToUtc(DateTime? value)
    {
        if (!value.HasValue) return null;
        return value.Value.Kind switch
        {
            DateTimeKind.Utc => value.Value,
            DateTimeKind.Local => value.Value.ToUniversalTime(),
            _ => VnTime.VnToUtc(DateTime.SpecifyKind(value.Value, DateTimeKind.Unspecified))
        };
    }
}
