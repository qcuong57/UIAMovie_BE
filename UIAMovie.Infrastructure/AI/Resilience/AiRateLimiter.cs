using System.Globalization;
using System.Threading.RateLimiting;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace UIAMovie.Infrastructure.AI.Resilience;

public interface IAiRateLimiter
{
    ValueTask<RateLimitLease> AcquireAsync(int permits = 1, CancellationToken cancellationToken = default);
}

/// <summary>Distributed sliding-window limiter for the shared Groq quota.</summary>
public sealed class RedisAiRateLimiter : IAiRateLimiter
{
    private const string Key = "ratelimit:ai:groq";
    private const string AcquireScript = """
        local now = redis.call('TIME')
        local nowMs = (now[1] * 1000) + math.floor(now[2] / 1000)
        local windowMs = tonumber(ARGV[1])
        local limit = tonumber(ARGV[2])
        local permits = tonumber(ARGV[3])
        local memberPrefix = ARGV[4]
        local cutoff = nowMs - windowMs

        redis.call('ZREMRANGEBYSCORE', KEYS[1], 0, cutoff)
        local count = redis.call('ZCARD', KEYS[1])

        if count + permits > limit then
            local oldest = redis.call('ZRANGE', KEYS[1], 0, 0, 'WITHSCORES')
            local retryAfter = windowMs
            if #oldest >= 2 then
                retryAfter = math.max(1, tonumber(oldest[2]) + windowMs - nowMs)
            end
            redis.call('PEXPIRE', KEYS[1], windowMs)
            return { 0, retryAfter }
        end

        for i = 1, permits do
            redis.call('ZADD', KEYS[1], nowMs, memberPrefix .. ':' .. i)
        end
        redis.call('PEXPIRE', KEYS[1], windowMs)
        return { 1, 0 }
        """;

    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisAiRateLimiter> _logger;
    private readonly int _permitLimit;
    private readonly TimeSpan _window = TimeSpan.FromMinutes(1);

    public RedisAiRateLimiter(IConnectionMultiplexer redis, int permitsPerMinute, ILogger<RedisAiRateLimiter> logger)
    {
        _redis = redis;
        _permitLimit = Math.Clamp(permitsPerMinute, 1, 1000);
        _logger = logger;
    }

    public async ValueTask<RateLimitLease> AcquireAsync(int permits = 1, CancellationToken cancellationToken = default)
    {
        if (permits is < 1 or > 1000)
            return new RedisRateLimitLease(false, _window);

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!_redis.IsConnected)
                return new RedisRateLimitLease(false, _window);

            var result = (RedisResult[]?)await _redis.GetDatabase().ScriptEvaluateAsync(
                AcquireScript,
                new[] { (RedisKey)Key },
                new RedisValue[]
                {
                    (long)_window.TotalMilliseconds,
                    _permitLimit,
                    permits,
                    Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)
                });

            if (result is not { Length: >= 2 })
                return new RedisRateLimitLease(false, _window);

            var acquired = (int)result[0] == 1;
            var retryAfterMs = Math.Max(1, (long)result[1]);
            return new RedisRateLimitLease(acquired, TimeSpan.FromMilliseconds(retryAfterMs));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "[AI RateLimit] Redis unavailable; rejecting AI provider request.");
            return new RedisRateLimitLease(false, _window);
        }
    }

    private sealed class RedisRateLimitLease : RateLimitLease
    {
        private readonly bool _isAcquired;
        private readonly TimeSpan _retryAfter;

        public RedisRateLimitLease(bool isAcquired, TimeSpan retryAfter)
        {
            _isAcquired = isAcquired;
            _retryAfter = retryAfter;
        }

        public override bool IsAcquired => _isAcquired;

        public override IEnumerable<string> MetadataNames =>
            _isAcquired ? Array.Empty<string>() : new[] { MetadataName.RetryAfter.Name };

        public override bool TryGetMetadata(string metadataName, out object? metadata)
        {
            if (!_isAcquired && metadataName == MetadataName.RetryAfter.Name)
            {
                metadata = _retryAfter;
                return true;
            }

            metadata = null;
            return false;
        }
    }
}
