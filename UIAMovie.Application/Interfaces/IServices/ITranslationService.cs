using UIAMovie.Application.DTOs;

namespace UIAMovie.Application.Interfaces.IServices;

public interface ITranslationService
{
    Task<TranslateTextResponseDTO> TranslateAsync(
        TranslateTextRequestDTO request,
        CancellationToken cancellationToken = default);
}
