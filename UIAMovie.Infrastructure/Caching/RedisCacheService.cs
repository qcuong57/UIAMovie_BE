// UIAMovie.Infrastructure/Caching/RedisCacheService.cs
using StackExchange.Redis;
using Newtonsoft.Json;
using UIAMovie.Application.Interfaces;
using Microsoft.Extensions.Logging;
using UIAMovie.Application.Interfaces.IServices;

namespace UIAMovie.Infrastructure.Caching;

public class RedisCacheService : ICacheService
{
    private readonly IConnectionMultiplexer    _redis;
    private readonly ILogger<RedisCacheService> _logger;

    // Upstash free: 256 KB per value. Cảnh báo nếu vượt quá.
    private const int MAX_VALUE_BYTES = 200_000;

    public RedisCacheService(
        IConnectionMultiplexer redis,
        ILogger<RedisCacheService> logger)
    {
        _redis  = redis;
        _logger = logger;
    }

    // ── Lấy database an toàn ─────────────────────────────────────────────────

    private IDatabase? TryGetDb()
    {
        try
        {
            return _redis.IsConnected ? _redis.GetDatabase() : null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] Không thể lấy database");
            return null;
        }
    }

    // ── Get ──────────────────────────────────────────────────────────────────

    public async Task<T?> GetAsync<T>(string key)
    {
        try
        {
            var db  = TryGetDb();
            if (db == null) return default;

            var val = await db.StringGetAsync(key);
            if (val.IsNull) return default;

            return JsonConvert.DeserializeObject<T>(val.ToString());
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] GetAsync '{Key}' thất bại", key);
            return default;
        }
    }

    // ── Set ──────────────────────────────────────────────────────────────────

    public async Task SetAsync<T>(string key, T value, TimeSpan? expiry = null)
    {
        try
        {
            var db = TryGetDb();
            if (db == null) return;

            var json = JsonConvert.SerializeObject(value,
                new JsonSerializerSettings { ReferenceLoopHandling = ReferenceLoopHandling.Ignore });

            // Cảnh báo nếu value quá lớn (Upstash limit)
            if (json.Length > MAX_VALUE_BYTES)
            {
                _logger.LogWarning(
                    "[Redis] Key '{Key}' có size {Size} bytes > {Max} bytes — bỏ qua cache",
                    key, json.Length, MAX_VALUE_BYTES);
                return;
            }

            await db.StringSetAsync(key, json,
                expiry.HasValue ? new Expiration(expiry.Value) : Expiration.Persist,
                ValueCondition.Always);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] SetAsync '{Key}' thất bại", key);
        }
    }

    // ── Remove single ────────────────────────────────────────────────────────

    public async Task RemoveAsync(string key)
    {
        try
        {
            var db = TryGetDb();
            if (db == null) return;
            await db.KeyDeleteAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] RemoveAsync '{Key}' thất bại", key);
        }
    }

    // ── Remove many (pipeline) ───────────────────────────────────────────────
    //
    // Thay vì N lần await KeyDeleteAsync() tuần tự (N × round-trip),
    // dùng pipeline gửi tất cả lệnh trong 1 round-trip duy nhất.
    // Với Upstash (~80ms/call), xóa 5 key:
    //   Trước: 5 × 80ms = 400ms
    //   Sau:   1 × 80ms =  80ms  +  tiết kiệm 4 commands quota

    public async Task RemoveManyAsync(params string[] keys)
    {
        if (keys == null || keys.Length == 0) return;
        if (keys.Length == 1) { await RemoveAsync(keys[0]); return; }

        try
        {
            var db = TryGetDb();
            if (db == null) return;

            var batch = db.CreateBatch();

            var tasks = keys
                .Where(k => !string.IsNullOrEmpty(k))
                .Select(k => batch.KeyDeleteAsync(k))
                .ToList();

            batch.Execute(); // gửi tất cả trong 1 round-trip
            await Task.WhenAll(tasks);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] RemoveManyAsync thất bại ({Count} keys)", keys.Length);
        }
    }

    // ── Increment (nguyên tử) ────────────────────────────────────────────────
    // INCR + đặt TTL chỉ ở lần đầu, trong một script Lua nên không có khoảng hở giữa hai lệnh.
    // Lỗi Redis → trả int.MaxValue (từ chối): bộ đếm dùng cho giới hạn thử OTP nên fail-closed.

    private const string IncrScript = @"
local v = redis.call('INCR', KEYS[1])
if v == 1 then redis.call('PEXPIRE', KEYS[1], ARGV[1]) end
return v";

    public async Task<long> IncrementAsync(string key, TimeSpan window)
    {
        try
        {
            var db = TryGetDb();
            if (db == null) return int.MaxValue;

            var res = await db.ScriptEvaluateAsync(
                IncrScript,
                new RedisKey[] { key },
                new RedisValue[] { (long)window.TotalMilliseconds });
            return (long)res;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] IncrementAsync '{Key}' thất bại", key);
            return int.MaxValue;
        }
    }

    // ── TryRemove: true nếu CHÍNH lời gọi này xóa được key (dùng để dùng-một-lần) ─

    public async Task<bool> TryRemoveAsync(string key)
    {
        try
        {
            var db = TryGetDb();
            if (db == null) return false;
            return await db.KeyDeleteAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] TryRemoveAsync '{Key}' thất bại", key);
            return false;
        }
    }

    // Compare serialized cache value and delete it in one Redis operation.
    private const string CompareAndDeleteScript = @"
if redis.call('GET', KEYS[1]) == ARGV[1] then
    return redis.call('DEL', KEYS[1])
end
return 0";

    private const string CompareDeleteAndSetScript = @"
local current = redis.call('GET', KEYS[1])
local expected = ARGV[1]
if not current or #current ~= #expected then
    return 0
end
local difference = 0
for i = 1, #expected do
    difference = difference + math.abs(string.byte(current, i) - string.byte(expected, i))
end
if difference ~= 0 then return 0 end
redis.call('DEL', KEYS[1])
redis.call('PSETEX', KEYS[2], ARGV[3], ARGV[2])
return 1";

    public async Task<bool> TryConsumeValueAsync(string key, string expectedValue)
    {
        try
        {
            var db = TryGetDb();
            if (db == null) return false;
            var result = await db.ScriptEvaluateAsync(
                CompareAndDeleteScript,
                new RedisKey[] { key },
                new RedisValue[] { JsonConvert.SerializeObject(expectedValue) });
            return (long)result == 1;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] TryConsumeValueAsync '{Key}' thất bại", key);
            return false;
        }
    }

    public async Task<bool> TryConsumeAndSetAsync(
        string key, string expectedValue, string targetKey, string targetValue, TimeSpan expiry)
    {
        try
        {
            var db = TryGetDb();
            if (db == null || expiry <= TimeSpan.Zero) return false;
            var result = await db.ScriptEvaluateAsync(
                CompareDeleteAndSetScript,
                new RedisKey[] { key, targetKey },
                new RedisValue[]
                {
                    JsonConvert.SerializeObject(expectedValue),
                    JsonConvert.SerializeObject(targetValue),
                    Math.Max(1L, (long)expiry.TotalMilliseconds)
                });
            return (long)result == 1;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] TryConsumeAndSetAsync '{Key}' thất bại", key);
            return false;
        }
    }

    // ── Exists ───────────────────────────────────────────────────────────────

    public async Task<bool> ExistsAsync(string key)
    {
        try
        {
            var db = TryGetDb();
            if (db == null) return false;
            return await db.KeyExistsAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[Redis] ExistsAsync '{Key}' thất bại", key);
            return false;
        }
    }
}
