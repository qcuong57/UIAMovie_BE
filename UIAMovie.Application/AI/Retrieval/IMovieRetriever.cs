// UIAMovie.Application/AI/Retrieval/IMovieRetriever.cs
using UIAMovie.Application.AI.Models;
using UIAMovie.Application.DTOs;

namespace UIAMovie.Application.AI.Retrieval;

public interface IMovieRetriever
{
    Task<(List<AiCatalogItem> Items, List<MovieDTO> RawMovies, bool FallbackApplied)> RetrieveMoviesAsync(
        string message, 
        AiQueryHints hints,
        CancellationToken cancellationToken = default);
    
    Task<MovieDTO?> GetMovieDetailAsync(Guid id, CancellationToken cancellationToken = default);
    Task<List<AiCatalogItem>> SearchCatalogAsync(string query, CancellationToken cancellationToken = default);
    Task<List<AiCatalogItem>> GetTrendingCatalogAsync(int limit = 25, CancellationToken cancellationToken = default);
}
