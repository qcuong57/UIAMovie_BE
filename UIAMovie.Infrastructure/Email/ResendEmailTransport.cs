using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Configuration;
using UIAMovie.Application.Interfaces;

namespace UIAMovie.Infrastructure.Email;

public sealed class ResendEmailTransport : IEmailTransport
{
    private readonly HttpClient _httpClient;
    private readonly IConfiguration _configuration;

    public ResendEmailTransport(HttpClient httpClient, IConfiguration configuration)
    {
        _httpClient = httpClient;
        _configuration = configuration;
    }

    public async Task SendAsync(string toEmail, string subject, string htmlBody, string? textBody, Guid messageId,
        CancellationToken cancellationToken = default)
    {
        var apiKey = _configuration["Email:ResendApiKey"];
        var senderEmail = _configuration["Email:SenderEmail"];
        if (string.IsNullOrWhiteSpace(apiKey) || string.IsNullOrWhiteSpace(senderEmail))
            throw new InvalidOperationException("Resend email configuration is incomplete.");

        using var request = new HttpRequestMessage(HttpMethod.Post, "emails");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", apiKey);
        request.Headers.TryAddWithoutValidation("Idempotency-Key", messageId.ToString("N"));
        request.Content = JsonContent.Create(new ResendEmailRequest(
            $"{_configuration["Email:SenderName"]} <{senderEmail}>", toEmail, subject, htmlBody, textBody));

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private sealed record ResendEmailRequest(
        [property: JsonPropertyName("from")] string From,
        [property: JsonPropertyName("to")] string To,
        [property: JsonPropertyName("subject")] string Subject,
        [property: JsonPropertyName("html")] string Html,
        [property: JsonPropertyName("text")] string? Text);
}
