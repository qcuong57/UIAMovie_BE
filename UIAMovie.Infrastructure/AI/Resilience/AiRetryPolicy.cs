// UIAMovie.Infrastructure/AI/Resilience/AiRetryPolicy.cs
using Microsoft.Extensions.Logging;

namespace UIAMovie.Infrastructure.AI.Resilience;

public static class AiRetryPolicy
{
    public static async Task<HttpResponseMessage> ExecuteWithRetryAsync(
        Func<int, Task<HttpResponseMessage>> action,
        int maxRetries,
        ILogger logger,
        CancellationToken cancellationToken = default)
    {
        maxRetries = Math.Clamp(maxRetries, 1, 5);
        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var response = await action(attempt);

                if (response.StatusCode == System.Net.HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500)
                {
                    var retryAfter = response.Headers.RetryAfter?.Delta;
                    var delay = retryAfter is { } retryDelay
                        ? Math.Clamp((int)retryDelay.TotalMilliseconds, 250, 30_000)
                        : attempt * 1500;
                    logger.LogWarning("[AI Retry] HTTP {Code} — attempt {Attempt}/{Max}, waiting {Delay}ms",
                        (int)response.StatusCode, attempt, maxRetries, delay);

                    if (attempt < maxRetries)
                    {
                        response.Dispose();
                        await Task.Delay(delay, cancellationToken);
                        continue;
                    }
                }

                return response;
            }
            catch (HttpRequestException ex)
            {
                if (attempt == maxRetries)
                {
                    logger.LogError(ex, "[AI Retry] Mất kết nối tới máy chủ sau {Max} lần thử.", maxRetries);
                    throw;
                }
                await Task.Delay(1000 * attempt, cancellationToken);
            }
        }

        throw new HttpRequestException("Max retries reached without response.");
    }
}
