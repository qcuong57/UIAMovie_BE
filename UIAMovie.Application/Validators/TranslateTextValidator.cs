using FluentValidation;
using UIAMovie.Application.DTOs;

namespace UIAMovie.Application.Validators;

public sealed class TranslateTextValidator : AbstractValidator<TranslateTextRequestDTO>
{
    public TranslateTextValidator()
    {
        RuleFor(x => x.Text)
            .NotEmpty().WithMessage("Text không được để trống.")
            .MaximumLength(TranslateTextRequestDTO.MaxTextLength)
            .WithMessage("Text không được vượt quá 2.000 ký tự.");

        RuleFor(x => x.SourceLanguage)
            .Matches("^[A-Za-z-]+$")
            .When(x => !string.IsNullOrWhiteSpace(x.SourceLanguage))
            .WithMessage("SourceLanguage chỉ được chứa chữ cái và dấu gạch ngang.");

        RuleFor(x => x.TargetLanguage)
            .NotEmpty().WithMessage("TargetLanguage không được để trống.")
            .Matches("^[A-Za-z-]+$")
            .WithMessage("TargetLanguage chỉ được chứa chữ cái và dấu gạch ngang.");
    }
}
