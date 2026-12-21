// UIAMovie.Application/AI/Retrieval/UserContextRetriever.cs
using UIAMovie.Application.AI.Models;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Services;

namespace UIAMovie.Application.AI.Retrieval;

public class UserContextRetriever : IUserContextRetriever
{
    private readonly IPaymentService _paymentService;
    private readonly IMovieService _movieService;

    public UserContextRetriever(IPaymentService paymentService, IMovieService movieService)
    {
        _paymentService = paymentService;
        _movieService = movieService;
    }

    public async Task<AiUserContext> GetUserContextAsync(Guid? userId, CancellationToken cancellationToken = default)
    {
        if (!userId.HasValue || userId == Guid.Empty)
            return AiUserContext.Guest;

        var subStatus = await _paymentService.GetSubscriptionStatusAsync(userId.Value);
        var watchHistory = await _movieService.GetWatchHistoryAsync(userId.Value, limit: 10, cancellationToken: cancellationToken);
        var favorites = await _movieService.GetFavoritesAsync(userId.Value, limit: 10, cancellationToken: cancellationToken);

        return AiUserContext.From(
            subStatus,
            watchHistory.Select(h => h.MovieTitle),
            favorites.Select(f => f.MovieTitle));
    }
}
