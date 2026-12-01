using System.Collections.Concurrent;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces.IServices;

namespace UIAMovie.Application.Services;

/// <summary>
/// Gom telemetry theo giờ trong bộ nhớ cho trang admin. Phải đăng ký Singleton.
/// Dữ liệu theo từng instance và mất khi restart. Controller phải truyền vào DTO ĐÃ làm sạch.
/// </summary>
public sealed class PlayerTelemetryService : IPlayerTelemetryService
{
    private static readonly string[] VitalNames = { "LCP", "INP", "CLS", "TTFB", "FCP" };
    private static readonly TimeSpan Retention = TimeSpan.FromDays(32);
    private readonly ConcurrentDictionary<DateTime, Bucket> _buckets = new();

    public void RecordSession(PlayerSessionDTO session)
    {
        var bucket = GetBucket(DateTime.UtcNow);
        Interlocked.Increment(ref bucket.Sessions);
        Interlocked.Add(ref bucket.Errors, session.Errors?.Count ?? 0);
        Interlocked.Add(ref bucket.Stalls, Math.Clamp(session.StallCount, 0, 500));
        Add(ref bucket.WatchSeconds, Math.Clamp(Finite(session.WatchSeconds), 0, 24 * 3600));
        if (session.StartupMs is { } startup && double.IsFinite(startup) && startup >= 0)
        {
            Add(ref bucket.StartupMsTotal, Math.Min(startup, 120_000));
            Interlocked.Increment(ref bucket.StartupSamples);
        }
    }

    public void RecordVital(WebVitalDTO vital)
    {
        var i = Array.IndexOf(VitalNames, vital.Name);
        if (i < 0 || !double.IsFinite(vital.Value) || vital.Value < 0) return;
        var value = Math.Min(vital.Value, vital.Name == "CLS" ? 10 : 120_000);
        var bucket = GetBucket(DateTime.UtcNow);
        Add(ref bucket.VitalTotal[i], value);
        Interlocked.Increment(ref bucket.VitalSamples[i]);
        if (vital.Rating == "poor") Interlocked.Increment(ref bucket.VitalPoor[i]);
    }

    public Task<IReadOnlyList<PlayerTelemetryBucketDTO>> GetAsync(
        DateTime fromUtc, DateTime toUtcExclusive, CancellationToken cancellationToken = default)
    {
        var fromHour = Floor(fromUtc);
        var result = _buckets
            .Where(x => x.Key >= fromHour && x.Key < toUtcExclusive)
            .OrderBy(x => x.Key)
            .Select(x => x.Value.ToDto(x.Key))
            .ToArray();
        return Task.FromResult<IReadOnlyList<PlayerTelemetryBucketDTO>>(result);
    }

    private static DateTime Floor(DateTime t) =>
        new(t.Year, t.Month, t.Day, t.Hour, 0, 0, DateTimeKind.Utc);

    private static double Finite(double d) => double.IsFinite(d) ? d : 0;

    private Bucket GetBucket(DateTime timestamp)
    {
        var hour = Floor(timestamp);
        if (_buckets.TryGetValue(hour, out var existing)) return existing;

        var created = _buckets.GetOrAdd(hour, _ => new Bucket());
        var cutoff = hour - Retention; // chỉ dọn khi sang giờ mới
        foreach (var key in _buckets.Keys)
            if (key < cutoff) _buckets.TryRemove(key, out _);
        return created;
    }

    private static void Add(ref double location, double value)
    {
        double current;
        do
        {
            current = Volatile.Read(ref location);
        } while (Interlocked.CompareExchange(ref location, current + value, current) != current);
    }

    private sealed class Bucket
    {
        public long Sessions;
        public double WatchSeconds;
        public long Errors;
        public long Stalls;
        public double StartupMsTotal;
        public long StartupSamples;
        public readonly double[] VitalTotal = new double[VitalNames.Length];
        public readonly long[] VitalSamples = new long[VitalNames.Length];
        public readonly long[] VitalPoor = new long[VitalNames.Length];

        public PlayerTelemetryBucketDTO ToDto(DateTime hourUtc)
        {
            var vitals = new Dictionary<string, VitalAggDTO>();
            for (var i = 0; i < VitalNames.Length; i++)
            {
                var samples = Volatile.Read(ref VitalSamples[i]);
                if (samples == 0) continue;
                vitals[VitalNames[i]] = new VitalAggDTO
                {
                    Total = Volatile.Read(ref VitalTotal[i]),
                    Samples = samples,
                    Poor = Volatile.Read(ref VitalPoor[i]),
                };
            }

            return new PlayerTelemetryBucketDTO
            {
                HourUtc = hourUtc,
                Sessions = Volatile.Read(ref Sessions),
                WatchSeconds = Volatile.Read(ref WatchSeconds),
                Errors = Volatile.Read(ref Errors),
                Stalls = Volatile.Read(ref Stalls),
                StartupMsTotal = Volatile.Read(ref StartupMsTotal),
                StartupSamples = Volatile.Read(ref StartupSamples),
                Vitals = vitals,
            };
        }
    }
}