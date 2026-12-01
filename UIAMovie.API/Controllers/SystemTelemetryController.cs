// UIAMovie.API/Controllers/SystemTelemetryController.cs
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using UIAMovie.API.Services;
using UIAMovie.Application.Services;

namespace UIAMovie.Controllers;

/// <summary>[Admin] CPU, RAM, độ trễ API và database của chính backend (gom trong bộ nhớ).</summary>
[ApiController]
[Route("api/telemetry/system")]
[Authorize(Roles = "Admin")]
public class SystemTelemetryController : ControllerBase
{
    private readonly ISystemMetricsService _metrics;

    public SystemTelemetryController(ISystemMetricsService metrics) => _metrics = metrics;

    /// <param name="minutes">5–1440. Bước gộp: ≤60 phút → 1 phút; ≤360 → 5 phút; còn lại → 15 phút.</param>
    [HttpGet]
    public IActionResult Get([FromQuery] int minutes = 60)
    {
        minutes = Math.Clamp(minutes, 5, 1440);
        var step = minutes <= 60 ? 1 : minutes <= 360 ? 5 : 15;
        return Ok(_metrics.Get(minutes, step));
    }
}