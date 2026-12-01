// UIAMovie.API/Services/PlayerMetrics.cs
using System.Diagnostics.Metrics;

namespace UIAMovie.API.Services;

/// <summary>Metric QoE do client gửi lên (player, Web Vitals, thời gian gọi API phía client).</summary>
public static class PlayerMetrics
{
    public const string MeterName = "UIAMovie.Player";
    static readonly Meter M = new(MeterName, "1.0");

    // Mọi tag đều đã được whitelist trong TelemetryController → số series bị chặn trên.
    public static readonly Counter<long> Sessions = M.CreateCounter<long>("player.sessions");
    public static readonly Counter<long> Errors = M.CreateCounter<long>("player.errors");
    public static readonly Counter<long> Stalls = M.CreateCounter<long>("player.stall_count");
    public static readonly Counter<long> LevelSwitches = M.CreateCounter<long>("player.level_switches");
    public static readonly Counter<long> LinkRejected = M.CreateCounter<long>("player.link_rejected");
    public static readonly Counter<long> LinkRecovery = M.CreateCounter<long>("player.link_recovery"); // tag result=ok|fail
    public static readonly Histogram<double> StartupMs = M.CreateHistogram<double>("player.startup", "ms");
    public static readonly Histogram<double> AdMs = M.CreateHistogram<double>("player.ad_wait", "ms");
    public static readonly Histogram<double> StallMs = M.CreateHistogram<double>("player.stall_duration", "ms");
    public static readonly Histogram<double> WatchSeconds = M.CreateHistogram<double>("player.watch_time", "s");
    public static readonly Histogram<double> RebufferRatio = M.CreateHistogram<double>("player.rebuffer_ratio", "1");
    public static readonly Histogram<double> FragTtfbMs = M.CreateHistogram<double>("player.frag_ttfb", "ms");

    public static readonly Histogram<double> WebVital = M.CreateHistogram<double>("web.vital"); // tag name, route, device
    public static readonly Histogram<double> ClientApiMs = M.CreateHistogram<double>("client.api_duration", "ms");
    public static readonly Counter<long> ClientApiErrors = M.CreateCounter<long>("client.api_errors");
}

/// <summary>Metric phía server không có sẵn trong instrumentation: cache, rate limit, chờ lock.</summary>
public static class AppMetrics
{
    public const string MeterName = "UIAMovie.App";
    static readonly Meter M = new(MeterName, "1.0");

    /// <summary>group = tiền tố key (home, banners, playsession, user...) — KHÔNG đưa id vào tag.</summary>
    public static readonly Counter<long> CacheOps = M.CreateCounter<long>("cache.ops"); // tag group, result=hit|miss
    public static readonly Counter<long> RateLimited = M.CreateCounter<long>("ratelimit.rejected"); // tag policy
    public static readonly Histogram<double> LockWaitMs = M.CreateHistogram<double>("lock.wait", "ms"); // tag lock
    public static readonly Counter<long> TmdbRetries = M.CreateCounter<long>("tmdb.retries");

    /// <summary>"home:sections" → "home"; "user:revoked:abc" → "user".</summary>
    public static string GroupOf(string key)
    {
        var i = key.IndexOf(':');
        return i > 0 ? key[..i] : "other";
    }
}