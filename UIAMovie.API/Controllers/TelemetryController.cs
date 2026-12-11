// UIAMovie.API/Controllers/TelemetryController.cs
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UIAMovie.API.Services;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Application.Services;

namespace UIAMovie.Controllers;

/// <summary>
/// Nhận telemetry từ client và ghi vào metric; playback errors được lưu thêm để phục vụ Admin analytics.
/// Ẩn danh, luôn 204. Mọi giá trị tag đều được whitelist / chuẩn hoá để chặn bùng nổ cardinality.
/// </summary>
[ApiController]
[Route("api/telemetry")]
[EnableRateLimiting("telemetry")]
public class TelemetryController : ControllerBase
{
    private readonly IPlayerTelemetryService _telemetry;
    private readonly IPlaybackTelemetryService _playbackTelemetry;

    public TelemetryController(IPlayerTelemetryService telemetry, IPlaybackTelemetryService playbackTelemetry)
    {
        _telemetry = telemetry;
        _playbackTelemetry = playbackTelemetry;
    }

    const int MaxSessions = 20, MaxVitals = 20, MaxTimings = 50, MaxErrorsPerSession = 10;

    static readonly HashSet<string> Kinds = new() { "movie", "episode" };
    static readonly HashSet<string> Platforms = new() { "mse", "native" };
    static readonly HashSet<string> Devices = new() { "mobile", "desktop" };
    static readonly HashSet<string> Browsers = new() { "chrome", "firefox", "safari", "edge", "opera", "unknown" };
    static readonly HashSet<string> VitalNames = new() { "LCP", "INP", "CLS", "TTFB", "FCP" };
    static readonly HashSet<string> Ratings = new() { "good", "needs-improvement", "poor" };
    static readonly HashSet<string> Methods = new() { "GET", "POST", "PUT", "PATCH", "DELETE" };
    static readonly int[] Heights = { 144, 240, 360, 480, 720, 1080, 1440, 2160 };
    static readonly HashSet<string> ErrorCodes = new()
    {
        "HLS_NETWORK_ERROR", "HLS_MEDIA_ERROR", "HLS_OTHER_ERROR", "HLS_UNSUPPORTED",
        "FRAG_LOAD_ERROR", "MANIFEST_LOAD_ERROR", "LINK_REJECTED", "PLAY_REJECTED",
        "MEDIA_ERR_ABORTED", "MEDIA_ERR_NETWORK", "MEDIA_ERR_DECODE", "MEDIA_ERR_SRC_NOT_SUPPORTED",
    };

    // Chuẩn hoá route: GUID / số → :id. Giới hạn số route khác nhau để client xấu không tạo vô hạn series.
    static readonly Regex IdSegment = new(
        @"^([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}|\d+)$",
        RegexOptions.Compiled);
    static readonly ConcurrentDictionary<string, byte> KnownRoutes = new();
    const int MaxDistinctRoutes = 150;

    [HttpPost("player")]
    [AllowAnonymous]
    [RequestSizeLimit(32 * 1024)]
    public async Task<IActionResult> Ingest([FromBody] TelemetryBatchDTO? body, CancellationToken cancellationToken)
    {
        if (body == null) return NoContent();

        foreach (var s in (body.Sessions ?? new()).Take(MaxSessions))
        {
            RecordSession(s);
            await RecordPlaybackErrorsAsync(s, cancellationToken);
        }
        foreach (var v in (body.Vitals ?? new()).Take(MaxVitals)) RecordVital(v);
        foreach (var t in (body.ApiTimings ?? new()).Take(MaxTimings)) RecordApiTiming(t);

        return NoContent();
    }

    private async Task RecordPlaybackErrorsAsync(PlayerSessionDTO session, CancellationToken cancellationToken)
    {
        var errors = (session.Errors ?? new()).Where(ErrorCodes.Contains).Take(MaxErrorsPerSession);
        var kind = Pick(session.Kind, Kinds, "movie");
        var device = Pick(session.Device, Devices, "desktop");
        var browser = Pick(session.Browser, Browsers, "unknown");

        foreach (var errorCode in errors)
        {
            try
            {
                await _playbackTelemetry.RecordPlaybackErrorAsync(
                    kind, session.ContentId, errorCode, device, browser, cancellationToken);
            }
            catch
            {
                // Client telemetry is best effort and must not fail the beacon request.
            }
        }
    }

    /// <summary>[Admin] Số liệu tổng hợp theo giờ (UTC), tối đa 31 ngày.</summary>
    [HttpGet("player")]
    [Authorize(Roles = "Admin")]
    public async Task<IActionResult> GetPlayerTelemetry(
        [FromQuery] DateTime? from,
        [FromQuery] DateTime? to,
        CancellationToken cancellationToken)
    {
        var toUtc = ToUtc(to) ?? DateTime.UtcNow;
        var fromUtc = ToUtc(from) ?? toUtc.AddHours(-24);
        if (fromUtc >= toUtc || toUtc - fromUtc > TimeSpan.FromDays(31))
            return BadRequest(new { message = "Khoảng thời gian không hợp lệ hoặc vượt quá 31 ngày." });

        return Ok(await _telemetry.GetAsync(fromUtc, toUtc, cancellationToken));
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

    void RecordSession(PlayerSessionDTO s)
    {
        // Phiên không xem được giây nào và không lỗi → bỏ (người dùng mở rồi thoát)
        var watch = Clamp(s.WatchSeconds, 0, 24 * 3600);
        var errors = (s.Errors ?? new()).Where(ErrorCodes.Contains).Take(MaxErrorsPerSession).ToList();
        if (watch <= 0 && s.StartupMs is null && errors.Count == 0) return;

        var kind = Pick(s.Kind, Kinds, "movie");
        var platform = Pick(s.Platform, Platforms, "mse");
        var device = Pick(s.Device, Devices, "desktop");
        var quality = QualityTag(s.Quality);

        var stallCount = Math.Clamp(s.StallCount, 0, 500);
        var stallMs = Clamp(s.StallMs, 0, 24 * 3600 * 1000.0);

        // Chỉ đưa dữ liệu ĐÃ làm sạch vào bộ gom của trang admin
        _telemetry.RecordSession(new PlayerSessionDTO
        {
            StartupMs = s.StartupMs is { } st0 && IsFinite(st0) && st0 >= 0 ? Clamp(st0, 0, 120_000) : null,
            StallCount = stallCount,
            WatchSeconds = watch,
            Errors = errors,
        });

        var tags = new TagList { { "kind", kind }, { "platform", platform }, { "device", device } };
        PlayerMetrics.Sessions.Add(1, tags);

        if (s.StartupMs is { } st && IsFinite(st) && st >= 0)
            PlayerMetrics.StartupMs.Record(Clamp(st, 0, 120_000), tags);
        if (s.AdMs is { } ad && IsFinite(ad) && ad >= 0)
            PlayerMetrics.AdMs.Record(Clamp(ad, 0, 120_000), tags);

        if (stallCount > 0)
        {
            PlayerMetrics.Stalls.Add(stallCount, tags);
            PlayerMetrics.StallMs.Record(stallMs / stallCount, tags); // thời gian đứng trung bình mỗi lần
        }

        if (watch > 0)
        {
            var qTags = new TagList { { "kind", kind }, { "platform", platform }, { "device", device }, { "quality", quality } };
            PlayerMetrics.WatchSeconds.Record(watch, qTags);
            // Chỉ tính ratio khi đủ dữ liệu (≥ 10 s), tránh phiên cực ngắn làm méo
            if (watch >= 10)
                PlayerMetrics.RebufferRatio.Record(Math.Min(1.0, stallMs / (watch * 1000.0)), tags);
        }

        var switches = Math.Clamp(s.LevelSwitches, 0, 200);
        if (switches > 0) PlayerMetrics.LevelSwitches.Add(switches, tags);

        if (platform == "mse" && s.FragTtfbMs is { } f && IsFinite(f) && f >= 0)
            PlayerMetrics.FragTtfbMs.Record(Clamp(f, 0, 60_000), tags);

        var rejected = Math.Clamp(s.LinkRejected, 0, 50);
        if (rejected > 0) PlayerMetrics.LinkRejected.Add(rejected, tags);
        var ok = Math.Clamp(s.RecoveryOk, 0, 50);
        var fail = Math.Clamp(s.RecoveryFail, 0, 50);
        if (ok > 0) PlayerMetrics.LinkRecovery.Add(ok, new TagList { { "result", "ok" }, { "platform", platform } });
        if (fail > 0) PlayerMetrics.LinkRecovery.Add(fail, new TagList { { "result", "fail" }, { "platform", platform } });

        foreach (var code in errors)
            PlayerMetrics.Errors.Add(1, new TagList { { "code", code }, { "kind", kind }, { "platform", platform }, { "device", device } });
    }

    void RecordVital(WebVitalDTO v)
    {
        if (v.Name is null || !VitalNames.Contains(v.Name) || !IsFinite(v.Value) || v.Value < 0) return;

        // CLS là số không đơn vị (≈ 0–5); các chỉ số còn lại là ms
        var max = v.Name == "CLS" ? 10 : 120_000;
        var rating = Pick(v.Rating, Ratings, "unknown");

        _telemetry.RecordVital(new WebVitalDTO
        {
            Name = v.Name,
            Value = Clamp(v.Value, 0, max),
            Rating = rating,
        });

        PlayerMetrics.WebVital.Record(Clamp(v.Value, 0, max), new TagList
        {
            { "name", v.Name },
            { "rating", rating },
            { "route", NormalizeRoute(v.Route) },
            { "device", Pick(v.Device, Devices, "desktop") },
        });
    }

    static void RecordApiTiming(ClientApiTimingDTO t)
    {
        if (!IsFinite(t.DurationMs) || t.DurationMs < 0) return;
        var tags = new TagList
        {
            { "route", NormalizeRoute(t.Route) },
            { "method", Pick(t.Method?.ToUpperInvariant(), Methods, "GET") },
            { "status_class", StatusClass(t.Status) },
        };
        PlayerMetrics.ClientApiMs.Record(Clamp(t.DurationMs, 0, 120_000), tags);
        if (t.Status == 0 || t.Status >= 400) PlayerMetrics.ClientApiErrors.Add(1, tags);
    }

    // ── helpers ────────────────────────────────────────────────────────────
    static bool IsFinite(double d) => !double.IsNaN(d) && !double.IsInfinity(d);
    static double Clamp(double d, double min, double max) => !IsFinite(d) ? min : Math.Min(max, Math.Max(min, d));
    static string Pick(string? v, HashSet<string> allowed, string fallback) =>
        v != null && allowed.Contains(v) ? v : fallback;

    static string QualityTag(int? h)
    {
        if (h is null or <= 0) return "unknown";
        return Heights.OrderBy(x => Math.Abs(x - h.Value)).First() + "p";
    }

    static string StatusClass(int s) => s switch
    {
        0 => "network",
        >= 200 and < 300 => "2xx",
        >= 300 and < 400 => "3xx",
        >= 400 and < 500 => "4xx",
        >= 500 and < 600 => "5xx",
        _ => "other",
    };

    static string NormalizeRoute(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Length > 120 || raw[0] != '/') return "other";
        var path = raw.Split('?', '#')[0];
        var parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(p => IdSegment.IsMatch(p) ? ":id" : p.ToLowerInvariant());
        var route = "/" + string.Join('/', parts);
        if (route.Length > 80) return "other";
        if (KnownRoutes.ContainsKey(route)) return route;
        if (KnownRoutes.Count >= MaxDistinctRoutes) return "other";
        KnownRoutes.TryAdd(route, 0);
        return route;
    }
}
