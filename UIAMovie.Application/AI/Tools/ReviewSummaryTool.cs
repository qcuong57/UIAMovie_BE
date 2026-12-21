// UIAMovie.Application/AI/Tools/ReviewSummaryTool.cs
using UIAMovie.Application.AI.Models;
using UIAMovie.Application.AI.Security;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Application.Services;

namespace UIAMovie.Application.AI.Tools;

public class ReviewSummaryTool : IAiTool
{
    public string Name => "ReviewSummaryTool";
    private readonly IRatingReviewService _reviewService;
    private readonly IAiProvider _provider;

    public ReviewSummaryTool(IRatingReviewService reviewService, IAiProvider provider)
    {
        _reviewService = reviewService;
        _provider = provider;
    }

    public async Task<AiToolResult> ExecuteAsync(string input, IDictionary<string, object>? parameters = null, CancellationToken cancellationToken = default)
    {
        if (parameters == null) return new AiToolResult { Success = false, ErrorMessage = "Thiếu thông tin tác phẩm." };
        var hasMovie = parameters.TryGetValue("MovieId", out var movieObj) && movieObj is Guid;
        var hasShow = parameters.TryGetValue("TvShowId", out var showObj) && showObj is Guid;
        var movieId = hasMovie ? (Guid)movieObj! : Guid.Empty;
        var tvShowId = hasShow ? (Guid)showObj! : Guid.Empty;
        if (!hasMovie && !hasShow || hasMovie && hasShow)
            return new AiToolResult { Success = false, ErrorMessage = "Id tác phẩm không hợp lệ." };

        var title = parameters.TryGetValue("Title", out var t) ? t?.ToString() ?? "Phim" : "Phim";

        var reviewTexts = hasMovie
            ? await _reviewService.GetRecentMovieReviewTextsAsync(movieId, take: 5, cancellationToken: cancellationToken)
            : await _reviewService.GetRecentTvShowReviewTextsAsync(tvShowId, take: 5, cancellationToken: cancellationToken);

        if (reviewTexts.Count == 0)
        {
            return new AiToolResult
            {
                Success = true,
                ToolName = Name,
                Data = null,
                FormattedContext = $"Tác phẩm **{title}** hiện tại chưa có đánh giá nào từ cộng đồng."
            };
        }

        var prompt = MoviePrompts.BuildReviewUser(title, reviewTexts);
        var summary = await _provider.GenerateChatResponseAsync(
            new List<AiProviderMessage>
            {
                new() { Role = "system", Content = MoviePrompts.ReviewSystem },
                new() { Role = "user", Content = prompt }
            },
            new AiProviderOptions { Temperature = 0.2, MaxTokens = 200 }, cancellationToken);

        summary = AiOutputValidator.NormalizeText(summary, 1200);

        return new AiToolResult
        {
            Success = true,
            ToolName = Name,
            Data = summary,
            FormattedContext = summary
        };
    }
}
