// UIAMovie.API/Services/SystemMetricsService.cs
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace UIAMovie.API.Services;

public interface ISystemMetricsService
{
    SystemMetricsDTO Get(int minutes, int stepMinutes);
}

// ── DTO trả về trang admin ───────────────────────────────────────────────────

public sealed class SystemMetricsDTO
{
    public string InstanceId { get; init; } = "";
    public DateTime StartedAtUtc { get; init; }
    public long UptimeSeconds { get; init; }
    public int ProcessorCount { get; init; }
    public int StepMinutes { get; init; }
    public SystemNowDTO Now { get; init; } = new();
    public SystemSummaryDTO Summary { get; init; } = new();
    public List<SystemPointDTO> Points { get; init; } = new();
    public List<SystemRouteDTO> Routes { get; init; } = new();
}

/// <summary>Giá trị mới nhất (lấy mẫu mỗi 15 giây).</summary>
public sealed class SystemNowDTO
{
    public double CpuPercent { get; init; }
    public double RamMb { get; init; }
    public double HeapMb { get; init; }
    public int Threads { get; init; }
    public long PendingWork { get; init; }
    public double DbUsed { get; init; }
    public double DbIdle { get; init; }
    public double DbMax { get; init; }
    public double DbPending { get; init; }
}

/// <summary>Tổng hợp trên cả khoảng thời gian được chọn.</summary>
public sealed class SystemSummaryDTO
{
    public long Requests { get; init; }
    public long Errors5xx { get; init; }
    public double? AvgMs { get; init; }
    public double? P95Ms { get; init; }
    public long DbQueries { get; init; }
    public long DbFailed { get; init; }
    public double? DbAvgMs { get; init; }
    public double? DbP95Ms { get; init; }
}

public sealed class SystemPointDTO
{
    public DateTime T { get; init; }
    public long Requests { get; init; }
    public long Errors5xx { get; init; }
    public double? AvgMs { get; init; }
    public double? P95Ms { get; init; }
    public long DbQueries { get; init; }
    public long DbFailed { get; init; }
    public double? DbAvgMs { get; init; }
    public double? DbP95Ms { get; init; }
    public double? CpuPercent { get; init; }
    public double? RamMb { get; init; }
    public double? HeapMb { get; init; }
    public int? Threads { get; init; }
    public double? DbUsed { get; init; }
    public double? DbIdle { get; init; }
}

public sealed class SystemRouteDTO
{
    public string Route { get; init; } = "";
    public long Count { get; init; }
    public long Errors5xx { get; init; }
    public double AvgMs { get; init; }
    public double? P95Ms { get; init; }
    public double TotalMs { get; init; }
}

// ── Bộ gom ───────────────────────────────────────────────────────────────────

/// <summary>
/// Gom CPU, RAM, độ trễ API (ASP.NET Core) và database (Npgsql) theo từng phút trong bộ nhớ, giữ 25 giờ.
/// Đọc số liệu bằng MeterListener nên chạy song song với OpenTelemetry exporter, không ảnh hưởng nhau.
/// Dữ liệu theo từng instance và mất khi restart. Phải đăng ký Singleton + HostedService.
/// </summary>
public sealed class SystemMetricsService : BackgroundService, ISystemMetricsService
{
    // Ranh giới histogram (ms) tự quản lý để tính p95 gần đúng (lấy cận trên của bucket chứa p95)
    static readonly double[] Bounds = { 5, 10, 25, 50, 100, 250, 500, 1000, 2500, 5000, 10000 };
    static readonly int Slots = Bounds.Length + 1;
    const int RetentionMinutes = 25 * 60;
    const int MaxRoutes = 100;
    static readonly TimeSpan SampleEvery = TimeSpan.FromSeconds(15);

    readonly ConcurrentDictionary<long, Minute> _minutes = new();
    readonly DateTime _startedAt = DateTime.UtcNow;
    readonly string _instanceId;
    readonly Process _proc = Process.GetCurrentProcess();
    MeterListener? _listener;
    readonly ILogger<SystemMetricsService> _logger;

    TimeSpan _lastCpu;
    long _lastWall;

    // Giá trị mới nhất
    double _cpu, _ram, _heap, _dbIdle, _dbUsed, _dbMax, _dbPending;
    int _threads;
    long _pendingWork;

    public SystemMetricsService(ILogger<SystemMetricsService> logger)
    {
        _logger = logger;
        _instanceId = Environment.GetEnvironmentVariable("OTEL_SERVICE_INSTANCE_ID")
            ?? $"{Environment.MachineName}:{Environment.ProcessId}";
        _lastCpu = _proc.TotalProcessorTime;
        _lastWall = Stopwatch.GetTimestamp();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        StartListener();
        using var timer = new PeriodicTimer(SampleEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try { Sample(); }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "System telemetry sampling failed for instance {InstanceId}", _instanceId);
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            _listener?.Dispose();
        }
    }

    // ── Nguồn dữ liệu ────────────────────────────────────────────────────────

    void StartListener()
    {
        var l = new MeterListener();
        l.InstrumentPublished = (inst, listener) =>
        {
            var meter = inst.Meter.Name;
            if ((meter == "Microsoft.AspNetCore.Hosting" && inst.Name == "http.server.request.duration")
                || meter == "Npgsql")
                listener.EnableMeasurementEvents(inst);
        };
        l.SetMeasurementEventCallback<double>((inst, v, tags, _) => OnMeasurement(inst, v, tags));
        l.SetMeasurementEventCallback<long>((inst, v, tags, _) => OnMeasurement(inst, v, tags));
        l.SetMeasurementEventCallback<int>((inst, v, tags, _) => OnMeasurement(inst, v, tags));
        l.Start();
        _listener = l;
    }

    void Sample()
    {
        _proc.Refresh();
        var cpu = _proc.TotalProcessorTime;
        var now = Stopwatch.GetTimestamp();
        var wallMs = Stopwatch.GetElapsedTime(_lastWall, now).TotalMilliseconds;
        var cpuPct = wallMs > 0
            ? (cpu - _lastCpu).TotalMilliseconds / (wallMs * Environment.ProcessorCount) * 100
            : 0;
        cpuPct = Math.Clamp(cpuPct, 0, 100);
        _lastCpu = cpu;
        _lastWall = now;

        var ramMb = _proc.WorkingSet64 / 1048576.0;
        var heapMb = GC.GetTotalMemory(false) / 1048576.0;
        var threads = ThreadPool.ThreadCount;
        var pending = ThreadPool.PendingWorkItemCount;

        // Gauge của Npgsql (kết nối đang dùng / rảnh) là observable → phải kéo thủ công
        _listener?.RecordObservableInstruments();

        Volatile.Write(ref _cpu, cpuPct);
        Volatile.Write(ref _ram, ramMb);
        Volatile.Write(ref _heap, heapMb);
        _threads = threads;
        _pendingWork = pending;

        GetMinute(NowMinute()).AddSample(
            cpuPct, ramMb, heapMb, threads,
            Volatile.Read(ref _dbUsed), Volatile.Read(ref _dbIdle));
    }

    void OnMeasurement(Instrument inst, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        if (inst.Meter.Name == "Npgsql")
        {
            OnNpgsql(inst.Name, value, tags);
            return;
        }

        string? route = null;
        var status = 0;
        foreach (var t in tags)
        {
            if (t.Key == "http.route") route = t.Value as string;
            else if (t.Key == "http.response.status_code")
                status = t.Value is int s ? s : (t.Value is long ls ? (int)ls : 0);
        }

        route = string.IsNullOrEmpty(route) ? "other" : route.TrimStart('/');
        // Không tự đo chính các request telemetry (ingest + admin đọc) để khỏi làm lệch số liệu
        if (route.StartsWith("api/telemetry", StringComparison.OrdinalIgnoreCase)) return;

        var ms = Math.Max(0, value * 1000.0);
        var idx = BucketIndex(ms);
        var is5xx = status >= 500;

        var m = GetMinute(NowMinute());
        Interlocked.Increment(ref m.Http);
        if (is5xx) Interlocked.Increment(ref m.Http5xx);
        AddDouble(ref m.HttpSum, ms);
        Interlocked.Increment(ref m.HttpHist[idx]);

        var rs = GetRoute(m, route);
        if (rs is null) return;
        Interlocked.Increment(ref rs.Count);
        if (is5xx) Interlocked.Increment(ref rs.Errors);
        AddDouble(ref rs.Sum, ms);
        Interlocked.Increment(ref rs.Hist[idx]);
    }

    void OnNpgsql(string name, double value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        // Tên metric đổi giữa các bản Npgsql (8: commands.duration / connections.usage,
        // 9+: operation.duration / connection.count) → khớp theo phần đặc trưng của tên.
        if (name.EndsWith(".duration", StringComparison.Ordinal)
            && (name.Contains("commands", StringComparison.Ordinal) || name.Contains("operation", StringComparison.Ordinal))
            && !name.Contains("connection", StringComparison.Ordinal))
        {
            var ms = Math.Max(0, value * 1000.0);
            var m = GetMinute(NowMinute());
            Interlocked.Increment(ref m.Db);
            AddDouble(ref m.DbSum, ms);
            Interlocked.Increment(ref m.DbHist[BucketIndex(ms)]);
        }
        else if (name.Contains(".failed", StringComparison.Ordinal))
        {
            Interlocked.Add(ref GetMinute(NowMinute()).DbFailed, (long)value);
        }
        else if (name == "db.client.connections.usage" || name == "db.client.connection.count")
        {
            foreach (var t in tags)
            {
                if (t.Key != "state" && !t.Key.EndsWith(".state", StringComparison.Ordinal)) continue;
                var state = t.Value as string;
                if (state == "used") Volatile.Write(ref _dbUsed, value);
                else if (state == "idle") Volatile.Write(ref _dbIdle, value);
            }
        }
        else if (name.EndsWith("connections.max", StringComparison.Ordinal)
                 || name.EndsWith("connection.max", StringComparison.Ordinal))
        {
            Volatile.Write(ref _dbMax, value);
        }
        else if (name.Contains("pending_requests", StringComparison.Ordinal))
        {
            Volatile.Write(ref _dbPending, value);
        }
    }

    // ── Đọc ──────────────────────────────────────────────────────────────────

    public SystemMetricsDTO Get(int minutes, int stepMinutes)
    {
        minutes = Math.Clamp(minutes, 5, 1440);
        var step = Math.Clamp(stepMinutes, 1, 60);

        var nowMin = NowMinute();
        var windowStart = nowMin - minutes + 1;
        var first = windowStart / step * step;

        var points = new List<SystemPointDTO>();
        var total = new Agg();
        for (var s = first; s <= nowMin; s += step)
        {
            var agg = new Agg();
            for (var k = s; k < s + step; k++)
            {
                if (!_minutes.TryGetValue(k, out var m)) continue;
                agg.Add(m);
                if (k >= windowStart) total.Add(m);
            }
            points.Add(agg.ToPoint(DateTimeOffset.FromUnixTimeSeconds(s * 60).UtcDateTime));
        }

        return new SystemMetricsDTO
        {
            InstanceId = _instanceId,
            StartedAtUtc = _startedAt,
            UptimeSeconds = (long)(DateTime.UtcNow - _startedAt).TotalSeconds,
            ProcessorCount = Environment.ProcessorCount,
            StepMinutes = step,
            Now = new SystemNowDTO
            {
                CpuPercent = Volatile.Read(ref _cpu),
                RamMb = Volatile.Read(ref _ram),
                HeapMb = Volatile.Read(ref _heap),
                Threads = _threads,
                PendingWork = _pendingWork,
                DbUsed = Volatile.Read(ref _dbUsed),
                DbIdle = Volatile.Read(ref _dbIdle),
                DbMax = Volatile.Read(ref _dbMax),
                DbPending = Volatile.Read(ref _dbPending),
            },
            Summary = total.ToSummary(),
            Points = points,
            Routes = total.ToRoutes(),
        };
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    static long NowMinute() => DateTimeOffset.UtcNow.ToUnixTimeSeconds() / 60;

    static int BucketIndex(double ms)
    {
        for (var i = 0; i < Bounds.Length; i++)
            if (ms <= Bounds[i]) return i;
        return Bounds.Length;
    }

    static double? Percentile(long[] hist, long total, double p)
    {
        if (total <= 0) return null;
        var target = (long)Math.Ceiling(total * p);
        long cum = 0;
        for (var i = 0; i < hist.Length; i++)
        {
            cum += Volatile.Read(ref hist[i]);
            if (cum >= target) return i < Bounds.Length ? Bounds[i] : Bounds[^1] * 2;
        }
        return Bounds[^1] * 2;
    }

    static void AddDouble(ref double location, double value)
    {
        double current;
        do
        {
            current = Volatile.Read(ref location);
        } while (Interlocked.CompareExchange(ref location, current + value, current) != current);
    }

    Minute GetMinute(long key)
    {
        if (_minutes.TryGetValue(key, out var existing)) return existing;
        var created = _minutes.GetOrAdd(key, _ => new Minute());
        var cutoff = key - RetentionMinutes; // chỉ dọn khi sang phút mới
        foreach (var k in _minutes.Keys)
            if (k < cutoff) _minutes.TryRemove(k, out _);
        return created;
    }

    static RouteStat? GetRoute(Minute minute, string route)
    {
        if (minute.Routes.TryGetValue(route, out var existing)) return existing;
        if (minute.Routes.Count >= MaxRoutes) return null; // chặn route lạ làm phình bộ nhớ
        return minute.Routes.GetOrAdd(route, _ => new RouteStat());
    }

    sealed class RouteStat
    {
        public long Count, Errors;
        public double Sum;
        public readonly long[] Hist = new long[Slots];

        public void Add(RouteStat source)
        {
            Count += Volatile.Read(ref source.Count);
            Errors += Volatile.Read(ref source.Errors);
            Sum += Volatile.Read(ref source.Sum);
            for (var i = 0; i < Slots; i++)
                Hist[i] += Volatile.Read(ref source.Hist[i]);
        }
    }

    sealed class Minute
    {
        public long Http, Http5xx, Db, DbFailed;
        public double HttpSum, DbSum;
        public readonly long[] HttpHist = new long[Slots];
        public readonly long[] DbHist = new long[Slots];
        public readonly ConcurrentDictionary<string, RouteStat> Routes = new();

        readonly object _lock = new();
        public int Samples;
        public double CpuSum, RamSum, HeapSum, DbUsedMax, DbIdleLast;
        public int ThreadsMax;

        public void AddSample(double cpu, double ram, double heap, int threads, double dbUsed, double dbIdle)
        {
            lock (_lock)
            {
                Samples++;
                CpuSum += cpu;
                RamSum += ram;
                HeapSum += heap;
                ThreadsMax = Math.Max(ThreadsMax, threads);
                DbUsedMax = Math.Max(DbUsedMax, dbUsed);
                DbIdleLast = dbIdle;
            }
        }

        public (int n, double cpu, double ram, double heap, int threads, double used, double idle) Snapshot()
        {
            lock (_lock) return (Samples, CpuSum, RamSum, HeapSum, ThreadsMax, DbUsedMax, DbIdleLast);
        }
    }

    sealed class Agg
    {
        long _http, _http5xx, _db, _dbFailed;
        double _httpSum, _dbSum;
        readonly long[] _httpHist = new long[Slots];
        readonly long[] _dbHist = new long[Slots];
        int _samples, _threads;
        double _cpu, _ram, _heap, _used, _idle;
        readonly Dictionary<string, RouteStat> _routes = new(StringComparer.Ordinal);

        public void Add(Minute m)
        {
            _http += Volatile.Read(ref m.Http);
            _http5xx += Volatile.Read(ref m.Http5xx);
            _db += Volatile.Read(ref m.Db);
            _dbFailed += Volatile.Read(ref m.DbFailed);
            _httpSum += Volatile.Read(ref m.HttpSum);
            _dbSum += Volatile.Read(ref m.DbSum);
            for (var i = 0; i < Slots; i++)
            {
                _httpHist[i] += Volatile.Read(ref m.HttpHist[i]);
                _dbHist[i] += Volatile.Read(ref m.DbHist[i]);
            }

            foreach (var route in m.Routes)
            {
                if (!_routes.TryGetValue(route.Key, out var target))
                    _routes[route.Key] = target = new RouteStat();
                target.Add(route.Value);
            }

            var s = m.Snapshot();
            if (s.n <= 0) return;
            _samples += s.n;
            _cpu += s.cpu;
            _ram += s.ram;
            _heap += s.heap;
            _threads = Math.Max(_threads, s.threads);
            _used = Math.Max(_used, s.used);
            _idle = s.idle;
        }

        public SystemPointDTO ToPoint(DateTime t) => new()
        {
            T = t,
            Requests = _http,
            Errors5xx = _http5xx,
            AvgMs = _http > 0 ? _httpSum / _http : null,
            P95Ms = Percentile(_httpHist, _http, 0.95),
            DbQueries = _db,
            DbFailed = _dbFailed,
            DbAvgMs = _db > 0 ? _dbSum / _db : null,
            DbP95Ms = Percentile(_dbHist, _db, 0.95),
            CpuPercent = _samples > 0 ? _cpu / _samples : null,
            RamMb = _samples > 0 ? _ram / _samples : null,
            HeapMb = _samples > 0 ? _heap / _samples : null,
            Threads = _samples > 0 ? _threads : null,
            DbUsed = _samples > 0 ? _used : null,
            DbIdle = _samples > 0 ? _idle : null,
        };

        public SystemSummaryDTO ToSummary() => new()
        {
            Requests = _http,
            Errors5xx = _http5xx,
            AvgMs = _http > 0 ? _httpSum / _http : null,
            P95Ms = Percentile(_httpHist, _http, 0.95),
            DbQueries = _db,
            DbFailed = _dbFailed,
            DbAvgMs = _db > 0 ? _dbSum / _db : null,
            DbP95Ms = Percentile(_dbHist, _db, 0.95),
        };

        public List<SystemRouteDTO> ToRoutes() => _routes
            .Where(x => x.Value.Count > 0)
            .Select(x => new SystemRouteDTO
            {
                Route = x.Key,
                Count = x.Value.Count,
                Errors5xx = x.Value.Errors,
                AvgMs = x.Value.Sum / x.Value.Count,
                P95Ms = Percentile(x.Value.Hist, x.Value.Count, 0.95),
                TotalMs = x.Value.Sum,
            })
            .OrderByDescending(x => x.TotalMs)
            .Take(15)
            .ToList();
    }
}
