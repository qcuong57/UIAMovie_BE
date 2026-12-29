using System.Net;

namespace UIAMovie.Infrastructure.Email;

public static class GmailApiErrorClassifier
{
    public static EmailProviderException FromApiFailure(HttpStatusCode statusCode, IEnumerable<string>? reasons = null,
        Exception? innerException = null)
    {
        var status = (int)statusCode;
        var rateLimited = reasons?.Any(reason => reason is "rateLimitExceeded" or "userRateLimitExceeded") == true;
        return new EmailProviderException("Gmail", $"http_{status}", rateLimited || status is 408 or 429 || status >= 500, innerException);
    }

    public static EmailProviderException FromOAuthFailure(string? error, Exception? innerException = null)
    {
        var failureCode = string.IsNullOrWhiteSpace(error) ? "oauth_refresh_failed" : $"oauth_{error}";
        var transient = error is "temporarily_unavailable" or "server_error";
        return new EmailProviderException("Gmail", failureCode, transient, innerException);
    }
}
