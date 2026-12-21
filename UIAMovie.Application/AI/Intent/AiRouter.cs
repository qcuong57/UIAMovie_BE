// UIAMovie.Application/AI/Intent/AiRouter.cs
using UIAMovie.Application.AI.Models;

namespace UIAMovie.Application.AI.Intent;

public class AiRouter : IAiRouter
{
    public Task<AiRoute> RouteAsync(string message, IEnumerable<string>? recentHistory = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var intent = MoviePrompts.DetectIntent(message, recentHistory, null);

        return Task.FromResult(new AiRoute
        {
            Intent = intent,
            Confidence = 1.0,
            RequiresMovieSearch = intent is "movie" or "compare" or "review" or "mood",
            RequiresTvSearch = intent is "tvshow",
            RequiresSiteKnowledge = intent is "site",
            RequiresUserContext = true,
            RequiresTool = intent is "compare" or "review",
        });
    }
}
