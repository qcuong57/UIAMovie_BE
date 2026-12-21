using System.ComponentModel.DataAnnotations;

namespace UIAMovie.Application.DTOs;

public sealed class TranslateTextRequestDTO
{
    public const int MaxTextLength = 10_000;

    [Required(ErrorMessage = "Text không được để trống.")]
    [MaxLength(MaxTextLength, ErrorMessage = "Text không được vượt quá 10.000 ký tự.")]
    public string Text { get; set; } = string.Empty;

    [MaxLength(16, ErrorMessage = "SourceLanguage không hợp lệ.")]
    public string? SourceLanguage { get; set; }

    [Required(ErrorMessage = "TargetLanguage không được để trống.")]
    [MaxLength(16, ErrorMessage = "TargetLanguage không hợp lệ.")]
    public string TargetLanguage { get; set; } = string.Empty;
}

public sealed class TranslateTextResponseDTO
{
    public string Text { get; set; } = string.Empty;
    public string SourceLanguage { get; set; } = "auto";
    public string TargetLanguage { get; set; } = string.Empty;
}
