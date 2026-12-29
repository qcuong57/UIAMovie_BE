using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Options;

namespace UIAMovie.Infrastructure.Email;

public sealed class ResendEmailTransport : IEmailProviderTransport
{
    private readonly HttpClient _httpClient;
    private readonly IOptionsMonitor<EmailOptions> _options;

    public ResendEmailTransport(HttpClient httpClient, IOptionsMonitor<EmailOptions> options)
    {
        _httpClient = httpClient;
        _options = options;
    }

    public string ProviderName => EmailProviderNames.Resend;

    public async Task SendAsync(string toEmail, string subject, string htmlBody, string? textBody, Guid messageId,
        CancellationToken cancellationToken = default)
    {
        var settings = _options.CurrentValue.Providers.Resend;

        using var request = new HttpRequestMessage(HttpMethod.Post, "emails");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", messageId.ToString("N"));
        request.Content = JsonContent.Create(new ResendEmailRequest(
            $"{settings.SenderName} <{settings.SenderEmail}>", [toEmail], subject, htmlBody, textBody));

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException ex)
        { throw new EmailProviderException(ProviderName, "request_timeout", true, ex); }
        catch (HttpRequestException ex)
        { throw new EmailProviderException(ProviderName, "network_error", true, ex); }

        using (response)
        {
            if (response.IsSuccessStatusCode) return;
            var statusCode = (int)response.StatusCode;
            throw new EmailProviderException(ProviderName, $"http_{statusCode}", statusCode is 408 or 429 || statusCode >= 500);
        }
    }

    private sealed record ResendEmailRequest(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string[] To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("text")] [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text);
}
