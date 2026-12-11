using UIAMovie.Application.DTOs;
using UIAMovie.Application.Validators;

namespace UIAMovie.Tests;

public class TranslationValidatorTests
{
    private readonly TranslateTextValidator _validator = new();

    [Test]
    public void Rejects_empty_text()
    {
        var result = _validator.Validate(new TranslateTextRequestDTO
        {
            Text = " ",
            TargetLanguage = "vi"
        });

        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void Rejects_invalid_language_code()
    {
        var result = _validator.Validate(new TranslateTextRequestDTO
        {
            Text = "Hello",
            TargetLanguage = "vi<script>"
        });

        Assert.That(result.IsValid, Is.False);
    }

    [Test]
    public void Accepts_text_with_optional_source_language()
    {
        var result = _validator.Validate(new TranslateTextRequestDTO
        {
            Text = "Hello",
            SourceLanguage = "en",
            TargetLanguage = "vi"
        });

        Assert.That(result.IsValid, Is.True);
    }
}
