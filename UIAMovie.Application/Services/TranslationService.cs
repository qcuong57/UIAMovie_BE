using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Application.Options;

namespace UIAMovie.Application.Services;

public sealed class TranslationService : ITranslationService
{
    private readonly ITranslationProvider _provider;
    private readonly TranslationOptions _options;
    private readonly ILogger<TranslationService> _logger;

    public TranslationService(
        ITranslationProvider provider,
        IOptions<TranslationOptions> options,
        ILogger<TranslationService> logger)
    {
        _provider = provider;
        _options = options.Value;
        _logger = logger;
    }

    public async Task<TranslateTextResponseDTO> TranslateAsync(
        TranslateTextRequestDTO request,
        CancellationToken cancellationToken = default)
    {
        var text = request.Text.Trim();
        var sourceLanguage = string.IsNullOrWhiteSpace(request.SourceLanguage)
            ? "auto"
            : request.SourceLanguage.Trim().ToLowerInvariant();
        var targetLanguage = request.TargetLanguage.Trim().ToLowerInvariant();

        if (!string.Equals(_options.ApiProvider, "DeepL", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Translation:ApiProvider hiện chỉ hỗ trợ DeepL.");

        var translated = await _provider.TranslateAsync(
            text,
            sourceLanguage == "auto" ? null : sourceLanguage,
            targetLanguage,
            cancellationToken);

        if (translated == null || string.IsNullOrWhiteSpace(translated.Text))
        {
            _logger.LogWarning("Translation provider returned an empty response.");
            throw new InvalidOperationException("Translation provider không trả về kết quả.");
        }

        return new TranslateTextResponseDTO
        {
            Text = translated.Text.Trim(),
            SourceLanguage = translated.DetectedSourceLanguage?.ToLowerInvariant() ?? sourceLanguage,
            TargetLanguage = targetLanguage
        };
    }
}
