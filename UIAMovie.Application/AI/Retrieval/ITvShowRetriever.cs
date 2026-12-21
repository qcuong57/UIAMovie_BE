// UIAMovie.Application/AI/Retrieval/ITvShowRetriever.cs
using UIAMovie.Application.AI.Models;
using UIAMovie.Application.DTOs;

namespace UIAMovie.Application.AI.Retrieval;

public interface ITvShowRetriever
{
    Task<(List<AiCatalogItem> Items, List<TvShowSummaryDTO> RawShows, bool FallbackApplied)> RetrieveTvShowsAsync(
        string message, 
        AiQueryHints hints,
        CancellationToken cancellationToken = default);

    Task<TvShowDTO?> GetTvShowDetailAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<AiCatalogItem>> SearchCatalogAsync(string query, CancellationToken cancellationToken = default);
    Task<List<AiCatalogItem>> GetTrendingCatalogAsync(int limit = 25, CancellationToken cancellationToken = default);
}
