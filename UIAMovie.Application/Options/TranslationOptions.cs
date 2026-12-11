namespace UIAMovie.Application.Options;

public sealed class TranslationOptions
{
    public string ApiProvider { get; set; } = "DeepL";
    public string ApiKey { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api-free.deepl.com/v2/translate";
    public bool PreserveFormatting { get; set; } = true;
}
