using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces.IServices;

namespace UIAMovie.Controllers;

[ApiController]
[Route("api/translation")]
[EnableRateLimiting("ai")]
public sealed class TranslationController : ControllerBase
{
    private readonly ITranslationService _translationService;
    private readonly ILogger<TranslationController> _logger;

    public TranslationController(
        ITranslationService translationService,
        ILogger<TranslationController> logger)
    {
        _translationService = translationService;
        _logger = logger;
    }

    [HttpPost]
    public async Task<IActionResult> Translate(
        [FromBody] TranslateTextRequestDTO request,
        CancellationToken cancellationToken)
    {
        try
        {
            var result = await _translationService.TranslateAsync(request, cancellationToken);
            return Ok(new ApiResponseDTO<TranslateTextResponseDTO>
            {
                Data = result,
                Message = "Dịch thành công"
            });
        }
        catch (InvalidOperationException ex)
        {
            _logger.LogWarning(ex, "Translation service is unavailable or misconfigured.");
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ApiErrorResponseDTO
                {
                    Message = "Dịch vụ dịch hiện không khả dụng. Vui lòng thử lại sau.",
                    StatusCode = StatusCodes.Status503ServiceUnavailable
                });
        }
    }
}
