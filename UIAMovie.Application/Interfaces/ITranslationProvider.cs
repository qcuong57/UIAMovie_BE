namespace UIAMovie.Application.Interfaces;

public interface ITranslationProvider
{
    Task<TranslationProviderResult?> TranslateAsync(
        string text,
        string? sourceLanguage,
        string targetLanguage,
        CancellationToken cancellationToken = default);
}

public sealed class TranslationProviderResult
{
    public string Text { get; init; } = string.Empty;
    public string? DetectedSourceLanguage { get; init; }
}
