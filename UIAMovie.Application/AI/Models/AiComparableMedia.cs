namespace UIAMovie.Application.AI.Models;

public sealed record AiComparableMedia
{
    public Guid Id { get; init; }
    public string MediaType { get; init; } = "movie";
    public string Title { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public decimal? Rating { get; init; }
    public IReadOnlyList<string> Genres { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Cast { get; init; } = Array.Empty<string>();
    public string? Director { get; init; }
    public DateTime? ReleaseDate { get; init; }
    public int? Duration { get; init; }
    public DateTime? FirstAirDate { get; init; }
    public DateTime? LastAirDate { get; init; }
    public int? NumberOfSeasons { get; init; }
    public int? NumberOfEpisodes { get; init; }
    public int? EpisodeRuntime { get; init; }
    public string? Status { get; init; }
    public IReadOnlyList<AiComparableSeason> Seasons { get; init; } = Array.Empty<AiComparableSeason>();
    public string? PosterUrl { get; init; }
}

public sealed record AiComparableSeason(int Number, string Name, string? Overview, int EpisodeCount, DateTime? AirDate);
