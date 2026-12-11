using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Options;

namespace UIAMovie.Infrastructure.Translation;

public sealed class DeepLTranslationProvider : ITranslationProvider
{
    private readonly HttpClient _httpClient;
    private readonly TranslationOptions _options;
    private readonly ILogger<DeepLTranslationProvider> _logger;

    public DeepLTranslationProvider(
        HttpClient httpClient,
        IOptions<TranslationOptions> options,
        ILogger<DeepLTranslationProvider> logger)
    {
        _httpClient = httpClient;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<TranslationProviderResult?> TranslateAsync(
        string text,
        string? sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.ApiKey))
            throw new InvalidOperationException("Translation:ApiKey chưa được cấu hình.");

        var payload = new Dictionary<string, object>
        {
            ["text"] = new[] { text },
            ["target_lang"] = targetLanguage.ToUpperInvariant(),
            ["preserve_formatting"] = _options.PreserveFormatting
        };

        if (!string.IsNullOrWhiteSpace(sourceLanguage))
            payload["source_lang"] = sourceLanguage.ToUpperInvariant();

        using var request = new HttpRequestMessage(HttpMethod.Post, _options.BaseUrl)
        {
            Content = JsonContent.Create(payload)
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("DeepL-Auth-Key", _options.ApiKey);

        using var response = await _httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("DeepL translation failed with HTTP status {StatusCode}.", response.StatusCode);
            throw new InvalidOperationException("DeepL translation request failed.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var result = await JsonSerializer.DeserializeAsync<DeepLResponse>(stream, cancellationToken: cancellationToken);
        var translation = result?.Translations?.FirstOrDefault();

        return translation == null
            ? null
            : new TranslationProviderResult
            {
                Text = translation.Text ?? string.Empty,
                DetectedSourceLanguage = translation.DetectedSourceLanguage
            };
    }

    private sealed class DeepLResponse
    {
        [JsonPropertyName("translations")]
        public List<DeepLTranslation>? Translations { get; set; }
    }

    private sealed class DeepLTranslation
    {
        [JsonPropertyName("text")]
        public string? Text { get; set; }

        [JsonPropertyName("detected_source_language")]
        public string? DetectedSourceLanguage { get; set; }
    }
}
