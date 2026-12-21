// UIAMovie.Application/AI/Retrieval/MovieRetriever.cs
using UIAMovie.Application.AI.Models;
using UIAMovie.Application.DTOs;
using UIAMovie.Application.Services;

namespace UIAMovie.Application.AI.Retrieval;

public class MovieRetriever : IMovieRetriever
{
    private readonly IMovieService _movieService;
    private readonly ITvShowService _tvShowService;

    public MovieRetriever(IMovieService movieService, ITvShowService tvShowService)
    {
        _movieService = movieService;
        _tvShowService = tvShowService;
    }

    public async Task<MovieDTO?> GetMovieDetailAsync(Guid id, CancellationToken cancellationToken = default)
        => await _movieService.GetMovieByIdAsync(id, cancellationToken);

    public async Task<List<AiCatalogItem>> SearchCatalogAsync(string query, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = await _movieService.GetMoviesAsync(new FilterMoviesDTO { Search = query, PageSize = 20 }, cancellationToken);
        return page.Items.Select(AiCatalogItem.From).ToList();
    }

    public async Task<List<AiCatalogItem>> GetTrendingCatalogAsync(int limit = 25, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var trending = await _movieService.GetTrendingMoviesAsync();
        cancellationToken.ThrowIfCancellationRequested();
        return trending.Take(limit).Select(AiCatalogItem.From).ToList();
    }

    public async Task<(List<AiCatalogItem> Items, List<MovieDTO> RawMovies, bool FallbackApplied)> RetrieveMoviesAsync(
        string message, 
        AiQueryHints hints,
        CancellationToken cancellationToken = default)
    {
        var cleanTitle = CleanSearchQuery(hints.SimilarTo ?? message);
        var fallbackApplied = false;
        var searchByTitle = hints.SimilarTo is not null ||
                            (!hints.HasCatalogFilters && !hints.HasOnlyKindFilter && !hints.Recommendation) ||
                            (hints.HasOnlyKindFilter && !IsPureKindRequest(message, hints));

        var filter = new FilterMoviesDTO
        {
            Search = searchByTitle && !string.IsNullOrWhiteSpace(cleanTitle) ? cleanTitle : null,
            MinRating = hints.MinRating.HasValue ? (decimal)hints.MinRating.Value : null,
            FromReleaseDate = hints.FromYear.HasValue
                ? new DateTime(hints.FromYear.Value, 1, 1, 0, 0, 0, DateTimeKind.Utc) : null,
            ToReleaseDate = hints.ToYear.HasValue
                ? new DateTime(hints.ToYear.Value, 12, 31, 23, 59, 59, DateTimeKind.Utc) : null,
            OriginCountry = hints.CountryCode,
            IsUpcoming = hints.UpcomingOnly,
            SortBy = hints.Trending ? "views" : (hints.Newest ? "releasedate" : "rating"),
            SortDesc = true,
            PageSize = 25
        };

        var page = await _movieService.GetMoviesAsync(filter, cancellationToken);
        var rawMovies = page.Items.ToList();
        var candidates = FilterCandidates(rawMovies, hints);

        // 1. Fallback nếu kẹp filter gây 0 kết quả nhưng có tên
        if (!hints.HasExplicitYear && candidates.Count == 0 && searchByTitle && !string.IsNullOrWhiteSpace(cleanTitle) && hints.HasFilters)
        {
            var loosePage = await _movieService.GetMoviesAsync(new FilterMoviesDTO
            {
                Search = cleanTitle,
                PageSize = 25
            }, cancellationToken);

            if (loosePage.Items.Any())
            {
                rawMovies = loosePage.Items.ToList();
                candidates = FilterCandidates(rawMovies, hints);
                fallbackApplied = true;
            }
        }

        return (candidates, rawMovies, fallbackApplied);
    }

    private static bool IsPureKindRequest(string message, AiQueryHints hints)
    {
        var query = AiText.Slug(message);
        return hints.Kind == "movie" && query is "phim le" or "movie" or "movies" or "film" ||
               hints.Kind == "tv" && query is "phim bo" or "series" or "tv show" or "tvshow";
    }

    private static List<AiCatalogItem> FilterCandidates(List<MovieDTO> movies, AiQueryHints hints)
    {
        var catalog = movies.Select(AiCatalogItem.From).ToList();
        var filtered = hints.Apply(catalog, take: 25).ToList();
        var allowedIds = filtered.Select(x => x.Id).ToHashSet();

        movies.RemoveAll(movie => !allowedIds.Contains(movie.Id));
        return filtered;
    }

    private static string CleanSearchQuery(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        var text = AiText.StripLeadingPhrase(input,
            "cho mình thông tin về", "cho tôi thông tin về", "cho mình biết về", "cho tôi biết về");

        string[] prefixes =
        [
            "các diễn viên trong bộ phim", "các diễn viên trong phim", "diễn viên trong bộ phim", "diễn viên trong phim",
            "diễn viên của bộ phim", "diễn viên của phim", "dàn diễn viên của", "dàn diễn viên phim", "dàn diễn viên",
            "ai là diễn viên của", "ai là diễn viên trong", "ai đóng trong bộ phim", "ai đóng trong phim", "ai thủ vai trong phim",
            "đạo diễn của bộ phim", "đạo diễn của phim", "cast của", "diễn viên phim", "diễn viên trong", "diễn viên của", "ai đóng",
            "cho tôi thông tin về bộ phim", "cho tôi thông tin về series", "cho tôi thông tin về phim",
            "cho tôi thông tin bộ phim", "cho tôi thông tin series", "cho tôi thông tin phim",
            "cho tôi thông tin về", "cho tôi thông tin", "thông tin về bộ phim", "thông tin về series",
            "thông tin về phim", "thông tin bộ phim", "thông tin series", "thông tin phim", "thông tin về", "thông tin",
            "cho tôi biết về bộ phim", "cho tôi biết về series", "cho tôi biết về phim", "cho tôi biết về",
            "cho tôi xem bộ phim", "cho tôi xem series", "cho tôi xem phim", "cho tôi xem",
            "hãy giới thiệu bộ phim", "hãy giới thiệu series", "hãy giới thiệu phim", "giới thiệu bộ phim",
            "giới thiệu series", "giới thiệu phim",
            "review bộ phim", "review series", "review phim", "đánh giá bộ phim", "đánh giá series", "đánh giá phim",
            "tìm kiếm bộ phim", "tìm kiếm series", "tìm kiếm phim", "tìm bộ phim", "tìm series", "tìm phim",
            "nội dung bộ phim", "nội dung series", "nội dung phim", "cốt truyện bộ phim", "cốt truyện series",
            "cốt truyện phim", "trailer bộ phim", "trailer series", "trailer phim", "trailer",
            "xem bộ phim", "xem series", "xem phim", "bộ phim", "series", "phim", "tác phẩm"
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
