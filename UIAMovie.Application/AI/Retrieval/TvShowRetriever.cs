// UIAMovie.Application/AI/Retrieval/TvShowRetriever.cs
using UIAMovie.Application.AI.Models;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Services;

namespace UIAMovie.Application.AI.Retrieval;

public class TvShowRetriever : ITvShowRetriever
{
    private readonly ITvShowService _tvShowService;

    public TvShowRetriever(ITvShowService tvShowService)
    {
        _tvShowService = tvShowService;
    }

    public async Task<TvShowDTO?> GetTvShowDetailAsync(Guid id, CancellationToken cancellationToken = default)
        => await _tvShowService.GetTvShowByIdAsync(id, cancellationToken);

    public async Task<List<AiCatalogItem>> SearchCatalogAsync(string query, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await _tvShowService.GetTvShowsAsync(new FilterTvShowsDTO { Search = query, PageSize = 20 }, cancellationToken);
        return page.Items.Select(AiCatalogItem.From).ToList();
    }

    public async Task<List<AiCatalogItem>> GetTrendingCatalogAsync(int limit = 25, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var trending = await _tvShowService.GetTrendingTvShowsAsync();
        cancellationToken.ThrowIfCancellationRequested();
        return trending.Take(limit).Select(AiCatalogItem.From).ToList();
    }

    public async Task<(List<AiCatalogItem> Items, List<TvShowSummaryDTO> RawShows, bool FallbackApplied)> RetrieveTvShowsAsync(
        string message, 
        AiQueryHints hints,
        CancellationToken cancellationToken = default)
    {
        var cleanTitle = CleanSearchQuery(hints.SimilarTo ?? message);
        var fallbackApplied = false;
        var searchByTitle = hints.SimilarTo is not null ||
                            (!hints.HasCatalogFilters && !hints.HasOnlyKindFilter && !hints.Recommendation) ||
                            (hints.HasOnlyKindFilter && !IsPureKindRequest(message, hints));

        var filter = new FilterTvShowsDTO
        {
            Search = searchByTitle && !string.IsNullOrWhiteSpace(cleanTitle) ? cleanTitle : null,
            MinRating = hints.MinRating.HasValue ? (decimal)hints.MinRating.Value : null,
            FromFirstAirDate = hints.FromYear.HasValue
                ? new DateTime(hints.FromYear.Value, 1, 1, 0, 0, 0, DateTimeKind.Utc) : null,
            ToFirstAirDate = hints.ToYear.HasValue
                ? new DateTime(hints.ToYear.Value, 12, 31, 23, 59, 59, DateTimeKind.Utc) : null,
            OriginCountry = hints.CountryCode,
            IsUpcoming = hints.UpcomingOnly,
            SortBy = "rating",
            SortDesc = true,
            PageSize = 25
        };

        var page = await _tvShowService.GetTvShowsAsync(filter, cancellationToken);
        var rawShows = page.Items.ToList();
        var candidates = FilterCandidates(rawShows, hints);

        if (!hints.HasExplicitYear && candidates.Count == 0 && searchByTitle && !string.IsNullOrWhiteSpace(cleanTitle) && hints.HasFilters)
        {
            var loosePage = await _tvShowService.GetTvShowsAsync(new FilterTvShowsDTO
            {
                Search = cleanTitle,
                PageSize = 25
            }, cancellationToken);

            if (loosePage.Items.Any())
            {
                rawShows = loosePage.Items.ToList();
                candidates = FilterCandidates(rawShows, hints);
                fallbackApplied = true;
            }
        }

        return (candidates, rawShows, fallbackApplied);
    }

    private static bool IsPureKindRequest(string message, AiQueryHints hints)
    {
        var query = AiText.Slug(message);
        return hints.Kind == "movie" && query is "phim le" or "movie" or "movies" or "film" ||
               hints.Kind == "tv" && query is "phim bo" or "series" or "tv show" or "tvshow";
    }

    private static List<AiCatalogItem> FilterCandidates(List<TvShowSummaryDTO> shows, AiQueryHints hints)
    {
        var catalog = shows.Select(AiCatalogItem.From).ToList();
        var filtered = hints.Apply(catalog, take: 25).ToList();
        var allowedIds = filtered.Select(x => x.Id).ToHashSet();

        shows.RemoveAll(show => !allowedIds.Contains(show.Id));
        return filtered;
    }

    private static string CleanSearchQuery(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var text = AiText.StripLeadingPhrase(input,
            "cho mình thông tin về", "cho tôi thông tin về", "cho mình biết về", "cho tôi biết về");

        string[] prefixes =
        [
            "các diễn viên trong series", "các diễn viên trong phim bộ", "diễn viên trong series", "diễn viên trong phim bộ",
            "diễn viên của series", "diễn viên của phim bộ", "dàn diễn viên của", "dàn diễn viên", "ai đóng trong series",
            "ai là diễn viên của", "ai là diễn viên trong", "ai thủ vai trong series", "đạo diễn của series", "cast của",
            "diễn viên phim bộ", "diễn viên series", "diễn viên trong", "diễn viên của", "ai đóng", "phim",
            "cho tôi thông tin về series", "cho tôi thông tin series", "thông tin về series",
            "thông tin series", "xem series", "series", "phim bộ", "tìm phim bộ", "gợi ý phim bộ"
        ];

        foreach (var prefix in prefixes)
        {
            if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                text = text[prefix.Length..].Trim();
                break;
            }
        }

        foreach (var suffix in new[] { "gồm những ai", "là những ai", "là ai", "gồm ai" })
            if (text.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                text = text[..^suffix.Length].Trim();
                break;
            }

        text = AiText.StripTrailingPhrase(text,
            "nói về điều gì", "nói về gì", "kể về điều gì", "kể về gì", "nội dung là gì", "cốt truyện là gì");

        text = text.Trim('"', '\'', '“', '”', '`', '«', '»', '(', ')', '[', ']', '{', '}', ':', ';', ',', '.', '?', '!', ' ');
        return text.Length >= 2 ? text : input.Trim();
    }
}
