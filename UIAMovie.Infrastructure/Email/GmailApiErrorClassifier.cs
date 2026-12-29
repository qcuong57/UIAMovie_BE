using System.Net;

namespace UIAMovie.Infrastructure.Email;

public static class GmailApiErrorClassifier
{
    public static EmailProviderException FromApiFailure(HttpStatusCode statusCode, IEnumerable<string>? reasons = null,
        Exception? innerException = null)
    {
        var status = (int)statusCode;
        var reason = reasons?.FirstOrDefault(IsSafeReason);
        var rateLimited = reason is "rateLimitExceeded" or "userRateLimitExceeded";
        var failureCode = reason is null ? $"http_{status}" : $"http_{status}_{reason}";
        return new EmailProviderException("Gmail", failureCode, rateLimited || status is 408 or 429 || status >= 500,
            innerException);
    }

    public static EmailProviderException FromOAuthFailure(string? error, Exception? innerException = null)
    {
        var failureCode = string.IsNullOrWhiteSpace(error) ? "oauth_refresh_failed" : $"oauth_{error}";
        var transient = error is "temporarily_unavailable" or "server_error";
        return new EmailProviderException("Gmail", failureCode, transient, innerException);
    }

    private static bool IsSafeReason(string? reason) =>
        !string.IsNullOrWhiteSpace(reason) && reason.Length <= 64 && reason.All(character =>
            char.IsAsciiLetterOrDigit(character) || character == '_');
}
