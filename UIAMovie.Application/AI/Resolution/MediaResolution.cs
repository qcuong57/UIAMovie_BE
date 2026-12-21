using UIAMovie.Application.AI.Models;

namespace UIAMovie.Application.AI.Resolution;

public enum MediaResolutionState { Found, NotFound, Ambiguous }

public sealed record MediaResolutionCandidate(
    Guid EntityId,
    string MediaType,
    string MatchedTitle,
    double Confidence);

public sealed record MediaResolutionResult(
    MediaResolutionState State,
    Guid? EntityId,
    string? MediaType,
    string? MatchedTitle,
    double Confidence,
    IReadOnlyList<MediaResolutionCandidate> Candidates)
{
    public bool IsResolved => State == MediaResolutionState.Found && EntityId.HasValue;
    public static MediaResolutionResult NotFound() => new(MediaResolutionState.NotFound, null, null, null, 0, Array.Empty<MediaResolutionCandidate>());
}

public interface IMediaEntityResolver
{
    Task<MediaResolutionResult> ResolveAsync(string query, string? preferredMediaType = null, CancellationToken cancellationToken = default);
}
