using UIAMovie.Application.AI;
using UIAMovie.Application.AI.Models;
using UIAMovie.Application.AI.Retrieval;

namespace UIAMovie.Application.AI.Resolution;

public sealed class MediaEntityResolver : IMediaEntityResolver
{
    private readonly IMovieRetriever _movies;
    private readonly ITvShowRetriever _shows;

    public MediaEntityResolver(IMovieRetriever movies, ITvShowRetriever shows)
    {
        _movies = movies;
        _shows = shows;
    }

    public async Task<MediaResolutionResult> ResolveAsync(string query, string? preferredMediaType = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = query?.Trim() ?? string.Empty;
        if (text.Length < 2) return MediaResolutionResult.NotFound();

        var results = new List<(List<AiCatalogItem> Items, List<MediaResolutionCandidate> Candidates)>();
        if (!string.Equals(preferredMediaType, "tv", StringComparison.OrdinalIgnoreCase))
            results.Add(await ResolveMoviesAsync(text, cancellationToken));
        if (!string.Equals(preferredMediaType, "movie", StringComparison.OrdinalIgnoreCase))
            results.Add(await ResolveShowsAsync(text, cancellationToken));
        var candidates = results.SelectMany(x => x.Candidates)
            .OrderByDescending(x => x.Confidence)
            .Take(8)
            .ToList();
        if (candidates.Count == 0) return MediaResolutionResult.NotFound();

        var best = candidates[0];
        var tied = candidates.Where(x => best.Confidence - x.Confidence <= 0.06).ToList();
        if (best.Confidence < 0.72) return new(MediaResolutionState.NotFound, null, null, null, best.Confidence, candidates);
        if (tied.Count > 1) return new(MediaResolutionState.Ambiguous, null, null, null, best.Confidence, tied);
        return new(MediaResolutionState.Found, best.EntityId, best.MediaType, best.MatchedTitle, best.Confidence, candidates);
    }

    private async Task<(List<AiCatalogItem>, List<MediaResolutionCandidate>)> ResolveMoviesAsync(string query, CancellationToken ct)
    {
        var result = await _movies.SearchCatalogAsync(AiText.RemoveDiacritics(query), ct);
        return (result, Score(result, "movie", query));
    }

    private async Task<(List<AiCatalogItem>, List<MediaResolutionCandidate>)> ResolveShowsAsync(string query, CancellationToken ct)
    {
        var result = await _shows.SearchCatalogAsync(AiText.RemoveDiacritics(query), ct);
        return (result, Score(result, "tv", query));
    }

    private static List<MediaResolutionCandidate> Score(IEnumerable<AiCatalogItem> items, string kind, string query)
    {
        var wanted = AiText.Slug(query);
        return items.Select(item =>
        {
            var title = AiText.Slug(item.Title);
            var confidence = title == wanted ? 1.0 :
                title.Contains(wanted, StringComparison.Ordinal) || wanted.Contains(title, StringComparison.Ordinal) ? 0.86 :
                TokenSimilarity(wanted, title);
            return new MediaResolutionCandidate(item.Id, kind, item.Title, confidence);
        }).Where(x => x.Confidence >= 0.45).ToList();
    }

    private static double TokenSimilarity(string a, string b)
    {
        var left = a.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var right = b.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        if (left.Count == 0 || right.Count == 0) return 0;
        return 2.0 * left.Intersect(right).Count() / (left.Count + right.Count);
    }
}
