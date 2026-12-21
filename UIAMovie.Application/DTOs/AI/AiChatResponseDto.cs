// UIAMovie.Application/DTOs/AI/AiChatResponseDto.cs
namespace UIAMovie.Application.DTOs.AI;

public class AiChatResponseDto
{
    // Cấu trúc mới chuẩn RESTful
    public string Message { get; set; } = string.Empty;
    public string Intent { get; set; } = "movie";
    public List<AiRecommendationItemDto> Items { get; set; } = new();
    public List<AiActionDto> Actions { get; set; } = new();
    public AiResponseMetaDto Meta { get; set; } = new();

    // ── Giữ nguyên Backward Compatibility cho Frontend hiện tại ──
    public string Reply 
    { 
        get => Message; 
        set => Message = value; 
    }
    public List<MovieDTO> Movies { get; set; } = new();
    public List<TvShowSummaryDTO> TvShows { get; set; } = new();
    public List<AiComparableMediaDTO> CompareItems { get; set; } = new();
    public List<AiActorDto> Actors { get; set; } = new();
    public string? CompareTable { get; set; }
    public IReadOnlyList<string> SuggestedActions { get; set; } = Array.Empty<string>();
}

public class AiActorDto
{
    public Guid PersonId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Character { get; set; } = string.Empty;
    public string? ProfileUrl { get; set; }
    public int? TmdbPersonId { get; set; }
}

public class AiComparableMediaDTO
{
    public Guid Id { get; set; }
    public string MediaType { get; set; } = "movie";
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal? Rating { get; set; }
    public List<string> Genres { get; set; } = new();
    public List<string> Cast { get; set; } = new();
    public string? Director { get; set; }
    public DateTime? ReleaseDate { get; set; }
    public int? Duration { get; set; }
    public DateTime? FirstAirDate { get; set; }
    public DateTime? LastAirDate { get; set; }
    public int? NumberOfSeasons { get; set; }
    public int? NumberOfEpisodes { get; set; }
    public int? EpisodeRuntime { get; set; }
    public string? Status { get; set; }
    public string? PosterUrl { get; set; }
}

public class AiRecommendationItemDto
{
    public Guid Id { get; set; }
    public string Kind { get; set; } = "movie"; // "movie" | "tv"
    public string Title { get; set; } = string.Empty;
    public string? PosterUrl { get; set; }
    public decimal? Rating { get; set; }
    public int? Year { get; set; }
    public bool IsPremium { get; set; }
    public List<string> Genres { get; set; } = new();
}

public class AiActionDto
{
    public string Type { get; set; } = "chip"; // "chip" | "navigate" | "modal"
    public string Label { get; set; } = string.Empty;
    public string? Value { get; set; }
}

public class AiResponseMetaDto
{
    public string Provider { get; set; } = "groq";
    public int ProcessingTimeMs { get; set; }
    public bool FallbackApplied { get; set; }
}
