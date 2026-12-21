// UIAMovie.Application/Services/MovieService.cs

using UIAMovie.Application.DTOs;
using UIAMovie.Application.Interfaces;
using UIAMovie.Application.Interfaces.IRepositories;
using UIAMovie.Application.Interfaces.IServices;
using UIAMovie.Domain.Entities;
using UIAMovie.Application.Interfaces.IRepositories;

namespace UIAMovie.Application.Services;

public interface IMovieService
{
    Task<PaginatedDTO<MovieDTO>> GetMoviesAsync(FilterMoviesDTO filter, CancellationToken cancellationToken = default);
    Task<int> GetTotalCountAsync();
    Task<IEnumerable<TrendingMovieDTO>> GetTrendingMoviesAsync();
    Task<MovieDTO?> GetMovieByIdAsync(Guid movieId, CancellationToken cancellationToken = default);
    Task<MovieDTO?> GetMovieByTmdbIdAsync(int tmdbId);
    Task<Guid> CreateMovieAsync(CreateMovieDTO dto);
    Task<bool> UpdateMovieAsync(Guid movieId, UpdateMovieDTO dto);
    Task<bool> DeleteMovieAsync(Guid movieId);
    Task<IEnumerable<MovieDTO>> SearchMoviesAsync(string query);
    Task<IEnumerable<MovieDTO>> SearchMoviesByActorAsync(string actorName);
    Task<IEnumerable<MovieDTO>> GetMoviesByGenreAsync(Guid genreId);
    Task<IEnumerable<string>> GetAvailableCountriesAsync();
    Task<bool> AddVideoAsync(Guid movieId, string videoUrl, string videoType, string? quality);
    Task<bool> SetTrailerYoutubeAsync(Guid movieId, string youtubeUrl);
    Task<bool> DeleteVideoAsync(Guid videoId);
    Task<bool> AddFavoriteAsync(Guid userId, Guid movieId);
    Task<bool> RemoveFavoriteAsync(Guid userId, Guid movieId);
    Task<IEnumerable<FavoriteDTO>> GetFavoritesAsync(Guid userId, int limit = 20, CancellationToken cancellationToken = default);
    Task UpdateWatchProgressAsync(Guid userId, Guid movieId, int progressMinutes, bool isCompleted);
    /// <summary>Phiên bản chính xác theo giây (HLS player). durationSeconds NULL = không cập nhật tổng thời lượng.</summary>
    Task UpdateWatchProgressAsync(Guid userId, Guid movieId, int progressSeconds, int? durationSeconds, bool isCompleted);
    Task<IEnumerable<WatchHistoryDTO>> GetWatchHistoryAsync(Guid userId, int limit = 20, CancellationToken cancellationToken = default);
    Task<bool> DeleteWatchHistoryAsync(Guid userId, Guid historyId);
    Task ClearWatchHistoryAsync(Guid userId);
    Task<IEnumerable<string>> GetPersonImagesAsync(Guid personId);
    Task<IEnumerable<PersonSearchDTO>> SearchPersonsAsync(string query);
}

public class MovieService : IMovieService
{
    private readonly IMovieRepository _movieRepository;
    private readonly IRepository<MovieVideo> _videoRepository;
    private readonly IRepository<Favorite> _favoriteRepository;
    private readonly IRepository<WatchHistory> _watchHistoryRepository;
    private readonly IRepository<Person> _personRepository;
    private readonly IRepository<PersonImage> _personImageRepository;
    private readonly IRepository<MovieCast> _castRepository;
    private readonly IRepository<MovieDirector> _directorRepository;
    private readonly IRepository<MovieImage> _imageRepository;
    private readonly IRepository<MovieGenre> _movieGenreRepository;
    private readonly IRepository<Genre> _genreRepository;
    private readonly ICacheService _cacheService;
    private readonly ICloudinaryService _cloudinaryService;
    private readonly INotificationService _notificationService;
    private readonly IClock _clock;

    private const string TRENDING_CACHE_KEY = "movies:trending";
    private const string GENRE_CACHE_KEY = "movies:genre:{0}";
    private const string MOVIE_CACHE_KEY = "movie:{0}";

    private const string AI_CONTEXTS_CACHE_KEY = "ai:movie_contexts";
    private const string AI_ALL_DTOS_CACHE_KEY = "ai:all_movie_dtos";

    public MovieService(
        IMovieRepository movieRepository,
        IRepository<MovieVideo> videoRepository,
        IRepository<Favorite> favoriteRepository,
        IRepository<WatchHistory> watchHistoryRepository,
        IRepository<Person> personRepository,
        IRepository<PersonImage> personImageRepository,
        IRepository<MovieCast> castRepository,
        IRepository<MovieDirector> directorRepository,
        IRepository<MovieImage> imageRepository,
        IRepository<MovieGenre> movieGenreRepository,
        IRepository<Genre> genreRepository,
        ICloudinaryService cloudinaryService,
        ICacheService cacheService,
        INotificationService notificationService,
        IClock clock)
    {
        _movieRepository = movieRepository;
        _clock = clock;
        _videoRepository = videoRepository;
        _favoriteRepository = favoriteRepository;
        _watchHistoryRepository = watchHistoryRepository;
        _personRepository = personRepository;
        _personImageRepository = personImageRepository;
        _castRepository = castRepository;
        _directorRepository = directorRepository;
        _imageRepository = imageRepository;
        _movieGenreRepository = movieGenreRepository;
        _genreRepository = genreRepository;
        _cloudinaryService = cloudinaryService;
        _cacheService = cacheService;
        _notificationService = notificationService;
    }

    public async Task<PaginatedDTO<MovieDTO>> GetMoviesAsync(FilterMoviesDTO filter, CancellationToken cancellationToken = default)
    {
        var (movies, totalCount) = await _movieRepository.GetPagedAsync(filter, cancellationToken);
        var items = movies.Select(MapToDTO).ToList();

        return new PaginatedDTO<MovieDTO>
        {
            Items = items,
            TotalCount = totalCount,
            PageNumber = filter.Page,
            PageSize = filter.PageSize
        };
    }

    /// <summary>Tổng số phim khớp bộ lọc mặc định (cùng tiêu chí với danh sách). Lấy 1 bản ghi để chỉ tốn 1 truy vấn nhẹ.</summary>
    public async Task<int> GetTotalCountAsync()
    {
        var (_, totalCount) = await _movieRepository.GetPagedAsync(new FilterMoviesDTO { Page = 1, PageSize = 1 });
        return totalCount;
    }

    public async Task<IEnumerable<TrendingMovieDTO>> GetTrendingMoviesAsync()
    {
        var cached = await _cacheService.GetAsync<List<TrendingMovieDTO>>(TRENDING_CACHE_KEY);
        if (cached != null) return cached;

        var projections = await _movieRepository.GetTrendingAsync(_clock.Today, take: 20);

        var trending = projections
            .Select((p, index) =>
            {
                var dto = MapToTrendingDTO(p.Movie);
                dto.TrendingRank = index + 1;
                dto.Views7d = p.Views7d;
                dto.Views30d = p.Views30d;
                dto.TrendingScore = p.Score;
                return dto;
            })
            .ToList();

        await _cacheService.SetAsync(TRENDING_CACHE_KEY, trending, TimeSpan.FromMinutes(30));
        return trending;
    }

    public async Task<MovieDTO?> GetMovieByIdAsync(Guid movieId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var cacheKey = string.Format(MOVIE_CACHE_KEY, movieId);
        var cached = await _cacheService.GetAsync<MovieDTO>(cacheKey);
        if (cached != null) return cached;

        var movie = await _movieRepository.GetByIdWithDetailsAsync(movieId, cancellationToken);
        if (movie == null) return null;

        var dto = MapToDTO(movie);
        await _cacheService.SetAsync(cacheKey, dto, TimeSpan.FromHours(24));
        return dto;
    }

    public async Task<MovieDTO?> GetMovieByTmdbIdAsync(int tmdbId)
    {
        var movie = await _movieRepository.GetByTmdbIdAsync(tmdbId);
        return movie == null ? null : MapToDTO(movie);
    }

    public async Task<Guid> CreateMovieAsync(CreateMovieDTO dto)
    {
        if (dto.GenreIds.Any())
        {
            var distinctGenreIds = dto.GenreIds.Distinct().ToList();
            var existingGenres = await _genreRepository.FindAsync(g => distinctGenreIds.Contains(g.Id));
            var existingIds = existingGenres.Select(g => g.Id).ToHashSet();
            var missingIds = distinctGenreIds.Where(id => !existingIds.Contains(id)).ToList();

            if (missingIds.Any())
                throw new ArgumentException($"Thể loại không tồn tại: {string.Join(", ", missingIds)}");
        }

        var movie = new Movie
        {
            Title = dto.Title,
            Description = string.IsNullOrEmpty(dto.Description) ? dto.Title : dto.Description,
            ReleaseDate = dto.ReleaseDate.HasValue
                ? DateTime.SpecifyKind(dto.ReleaseDate.Value, DateTimeKind.Utc)
                : null,
            PosterUrl = dto.PosterUrl,
            BackdropUrl = dto.BackdropUrl,
            Duration = dto.Duration,
            ImdbRating = dto.ImdbRating,
            TmdbId = dto.TmdbId,
            ContentRating = dto.ContentRating,
            OriginCountry = dto.OriginCountry,
            IsPremium = dto.IsPremium,
            IsPublished = true
        };

        await _movieRepository.AddAsync(movie);
        await _movieRepository.SaveChangesAsync();

        try
        {
            if (dto.GenreIds.Any()) await SaveGenresAsync(movie.Id, dto.GenreIds);
            if (dto.Cast.Any()) await SaveCastAsync(movie.Id, dto.Cast);
            if (dto.Director != null) await SaveDirectorAsync(movie.Id, dto.Director);
            if (dto.Images.Any()) await SaveImagesAsync(movie.Id, dto.Images);
            if (dto.Trailers.Any()) await SaveTrailersAsync(movie.Id, dto.Trailers);
        }
        catch
        {
            _movieRepository.Remove(movie);
            await _movieRepository.SaveChangesAsync();
            throw;
        }

        await InvalidateMovieCachesAsync(movie.Id, dto.GenreIds);

        // Bắn thông báo phát hành phim mới kèm Poster[cite: 1]
        try
        {
            await _notificationService.BroadcastNotificationAsync(
                title: "Phim mới ra mắt!",
                message: $"Bộ phim \"{movie.Title}\" vừa được thêm vào kho phim. Xem ngay!",
                linkUrl: $"/movie/{movie.Id}/info",
                thumbnailUrl: movie.PosterUrl, // ← Kèm Poster URL
                type: "movie_release"
            );
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MovieService BroadcastNotification Error]: {ex}");
        }

        return movie.Id;
    }

    public async Task<bool> UpdateMovieAsync(Guid movieId, UpdateMovieDTO dto)
    {
        var movie = await _movieRepository.GetByIdAsync(movieId);
        if (movie == null) return false;

        movie.Title = dto.Title ?? movie.Title;
        movie.Description = dto.Description ?? movie.Description;
        movie.ImdbRating = dto.ImdbRating ?? movie.ImdbRating;
        if (dto.IsPremium.HasValue) movie.IsPremium = dto.IsPremium.Value;
        if (dto.PosterUrl != null) movie.PosterUrl = dto.PosterUrl;
        if (dto.BackdropUrl != null) movie.BackdropUrl = dto.BackdropUrl;
        movie.UpdatedAt = DateTime.UtcNow;

        _movieRepository.Update(movie);
        await _movieRepository.SaveChangesAsync();

        if (dto.Cast != null) await ReplaceCastAsync(movieId, dto.Cast);
        if (dto.Director != null) await ReplaceDirectorAsync(movieId, dto.Director);

        if (dto.GenreIds != null)
        {
            var distinctGenreIds = dto.GenreIds.Distinct().ToList();
            if (distinctGenreIds.Any())
            {
                var existingGenres = await _genreRepository.FindAsync(g => distinctGenreIds.Contains(g.Id));
                var existingIds = existingGenres.Select(g => g.Id).ToHashSet();
                var missingIds = distinctGenreIds.Where(id => !existingIds.Contains(id)).ToList();

                if (missingIds.Any())
                    throw new ArgumentException($"Thể loại không tồn tại: {string.Join(", ", missingIds)}");
            }
            await ReplaceGenresAsync(movieId, distinctGenreIds);
        }

        if (dto.BackdropImages != null)
        {
            await ReplaceImagesByTypeAsync(movieId, "backdrop", dto.BackdropImages);
        }

        var movieWithGenres = await _movieRepository.GetByIdWithDetailsAsync(movieId);
        var genreIds = movieWithGenres?.MovieGenres.Select(mg => mg.GenreId).ToList() ?? new();

        await InvalidateMovieCachesAsync(movieId, genreIds);
        return true;
    }

    public async Task<IEnumerable<PersonSearchDTO>> SearchPersonsAsync(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || query.Trim().Length < 2)
            return Enumerable.Empty<PersonSearchDTO>();

        var normalized = query.Trim().ToLower();
        var persons = await _personRepository.FindAsync(p => p.Name.ToLower().Contains(normalized));

        return persons
            .OrderBy(p => p.Name)
            .Take(20)
            .Select(p => new PersonSearchDTO
            {
                Id = p.Id,
                Name = p.Name,
                ProfileUrl = p.ProfileUrl,
                TmdbPersonId = p.TmdbPersonId
            });
    }

    public async Task<bool> DeleteMovieAsync(Guid movieId)
    {
        var movie = await _movieRepository.GetByIdWithDetailsAsync(movieId);
        if (movie == null) return false;

        foreach (var video in movie.MovieVideos ?? Enumerable.Empty<MovieVideo>())
        {
            var publicId = ExtractCloudinaryPublicId(video.VideoUrl);
            if (publicId != null)
            {
                try { await _cloudinaryService.DeleteFileAsync(publicId); } catch { }
            }
        }

        var personIds = movie.MovieCasts
            .Select(c => c.PersonId)
            .Concat(movie.MovieDirectors.Select(d => d.PersonId))
            .Distinct()
            .ToList();

        var genreIds = movie.MovieGenres.Select(mg => mg.GenreId).ToList();

        _movieRepository.Remove(movie);
        await _movieRepository.SaveChangesAsync();

        foreach (var personId in personIds)
        {
            var stillInCast = await _castRepository.FindOneAsync(c => c.PersonId == personId);
            var stillInDir = await _directorRepository.FindOneAsync(d => d.PersonId == personId);

            if (stillInCast == null && stillInDir == null)
            {
                var person = await _personRepository.GetByIdAsync(personId);
                if (person != null)
                {
                    _personRepository.Remove(person);
                    await _personRepository.SaveChangesAsync();
                }
            }
        }

        await InvalidateMovieCachesAsync(movieId, genreIds);
        return true;
    }

    public async Task<IEnumerable<MovieDTO>> SearchMoviesAsync(string query)
    {
        var normalizedKey = query.ToLower().Trim();
        var cacheKey = $"search:{normalizedKey}";

        var cached = await _cacheService.GetAsync<List<MovieDTO>>(cacheKey);
        if (cached != null) return cached;

        var movies = await _movieRepository.SearchByTitleAsync(query);
        var results = movies.Select(MapToDTO).ToList();

        await _cacheService.SetAsync(cacheKey, results, TimeSpan.FromMinutes(10));
        return results;
    }

    public async Task<IEnumerable<MovieDTO>> SearchMoviesByActorAsync(string actorName)
    {
        if (string.IsNullOrWhiteSpace(actorName)) return Enumerable.Empty<MovieDTO>();

        var cacheKey = $"search:actor:{actorName.ToLower().Trim()}";
        var cached = await _cacheService.GetAsync<List<MovieDTO>>(cacheKey);
        if (cached != null) return cached;

        var movies = await _movieRepository.GetMoviesByActorNameAsync(actorName);
        var results = movies.Select(MapToDTO).ToList();

        await _cacheService.SetAsync(cacheKey, results, TimeSpan.FromMinutes(10));
        return results;
    }

    public async Task<IEnumerable<MovieDTO>> GetMoviesByGenreAsync(Guid genreId)
    {
        var cacheKey = string.Format(GENRE_CACHE_KEY, genreId);
        var cached = await _cacheService.GetAsync<List<MovieDTO>>(cacheKey);
        if (cached != null) return cached;

        var movies = await _movieRepository.GetByGenreAsync(genreId);
        var results = movies.Select(MapToDTO).ToList();

        await _cacheService.SetAsync(cacheKey, results, TimeSpan.FromMinutes(15));
        return results;
    }

    public async Task<IEnumerable<string>> GetAvailableCountriesAsync()
        => await _movieRepository.GetAvailableCountriesAsync();

    public async Task<bool> AddVideoAsync(Guid movieId, string videoUrl, string videoType, string? quality)
    {
        var movie = await _movieRepository.GetByIdAsync(movieId);
        if (movie == null) return false;

        var oldVideos = await _videoRepository.FindAsync(
            v => v.MovieId == movieId && v.VideoType == videoType);

        foreach (var old in oldVideos)
        {
            var oldPublicId = ExtractCloudinaryPublicId(old.VideoUrl);
            if (oldPublicId != null)
            {
                try { await _cloudinaryService.DeleteFileAsync(oldPublicId); } catch { }
            }
            _videoRepository.Remove(old);
        }

        // Lưu metadata streaming để Playback API trả HLS chuẩn.
        // Chỉ video upload lên Cloudinary (không phải trailer YouTube) mới có PublicId.
        var newPublicId = ExtractCloudinaryPublicId(videoUrl);
        var isCloudinary = newPublicId != null;
        var isTrailer = videoType.StartsWith("trailer", StringComparison.OrdinalIgnoreCase);

        await _videoRepository.AddAsync(new MovieVideo
        {
            MovieId = movieId,
            VideoUrl = videoUrl,
            VideoType = videoType,
            Quality = quality,
            IsPublished = true,
            PublicId = newPublicId,
            Provider = isCloudinary ? "cloudinary" : (videoUrl.Contains("youtu") ? "youtube" : null),
            // PlaybackUrl để null: PlaybackService sẽ sinh link HLS từ PublicId.
            StreamingType = isCloudinary && !isTrailer ? "HLS" : null
        });
        await _videoRepository.SaveChangesAsync();

        await _cacheService.RemoveAsync(string.Format(MOVIE_CACHE_KEY, movieId));
        return true;
    }

    public async Task<bool> SetTrailerYoutubeAsync(Guid movieId, string youtubeUrl)
        => await AddVideoAsync(movieId, youtubeUrl, "trailer", quality: null);

    public async Task<bool> DeleteVideoAsync(Guid videoId)
    {
        var video = await _videoRepository.GetByIdAsync(videoId);
        if (video == null) return false;

        var publicId = ExtractCloudinaryPublicId(video.VideoUrl);
        if (publicId != null)
        {
            try { await _cloudinaryService.DeleteFileAsync(publicId); } catch { }
        }

        _videoRepository.Remove(video);
        await _videoRepository.SaveChangesAsync();

        await _cacheService.RemoveAsync(string.Format(MOVIE_CACHE_KEY, video.MovieId));
        return true;
    }

    // ─── Favorites ────────────────────────────────────────────────────────────

    public async Task<bool> AddFavoriteAsync(Guid userId, Guid movieId)
    {
        var existing = await _favoriteRepository.FindOneAsync(f => f.UserId == userId && f.MovieId == movieId);
        if (existing != null) return false;

        await _favoriteRepository.AddAsync(new Favorite { UserId = userId, MovieId = movieId });
        await _favoriteRepository.SaveChangesAsync();

        // ĐÃ XOÁ: Không gửi thông báo "Đã thêm vào yêu thích" để tránh spam người dùng
        return true;
    }

    public async Task<bool> RemoveFavoriteAsync(Guid userId, Guid movieId)
    {
        var favorite = await _favoriteRepository.FindOneAsync(f => f.UserId == userId && f.MovieId == movieId);
        if (favorite == null) return false;

        _favoriteRepository.Remove(favorite);
        await _favoriteRepository.SaveChangesAsync();
        return true;
    }

    public async Task<IEnumerable<FavoriteDTO>> GetFavoritesAsync(Guid userId, int limit = 20, CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 100);
        var favorites = (await _favoriteRepository.FindPageAsync(
            f => f.UserId == userId,
            f => f.Id,
            descending: true,
            limit, cancellationToken)).ToList();
        var movieIds = favorites.Select(f => f.MovieId).Distinct().ToList();
        var movies = await _movieRepository.GetPagedAsync(new FilterMoviesDTO
        {
            Ids = movieIds,
            PageSize = movieIds.Count > 0 ? movieIds.Count : 1
        });

        var movieMap = movies.Items.ToDictionary(m => m.Id);

        return favorites
            .Where(f => movieMap.ContainsKey(f.MovieId))
            .Select(f =>
            {
                var m = movieMap[f.MovieId];
                return new FavoriteDTO
                {
                    Id = f.Id,
                    MovieId = m.Id,
                    MovieTitle = m.Title,
                    PosterUrl = m.PosterUrl,
                    Rating = m.ImdbRating,
                    AddedAt = f.AddedAt
                };
            })
            .OrderByDescending(f => f.AddedAt)
            .ToList();
    }

    // ─── Watch History ────────────────────────────────────────────────────────

    // Giữ nguyên chữ ký cũ để controller/caller hiện có không vỡ — quy đổi phút → giây.
    public Task UpdateWatchProgressAsync(
        Guid userId, Guid movieId, int progressMinutes, bool isCompleted)
        => UpdateWatchProgressAsync(userId, movieId, Math.Max(0, progressMinutes) * 60, null, isCompleted);

    public async Task UpdateWatchProgressAsync(
        Guid userId, Guid movieId, int progressSeconds, int? durationSeconds, bool isCompleted)
    {
        if (durationSeconds is not > 0) durationSeconds = null;
        progressSeconds = Math.Clamp(progressSeconds, 0, durationSeconds ?? int.MaxValue);

        var existing = await _watchHistoryRepository.FindOneAsync(h => h.UserId == userId && h.MovieId == movieId);
        if (existing != null)
        {
            if (ApplyProgress(existing, progressSeconds, durationSeconds, isCompleted))
            {
                _watchHistoryRepository.Update(existing);
                await _watchHistoryRepository.SaveChangesAsync();
            }
            return;
        }

        var created = new WatchHistory
        {
            UserId = userId,
            MovieId = movieId,
            ProgressSeconds = progressSeconds,
            ProgressMinutes = progressSeconds / 60,
            Duration = durationSeconds,
            IsCompleted = isCompleted
        };
        await _watchHistoryRepository.AddAsync(created);

        try
        {
            await _watchHistoryRepository.SaveChangesAsync();
        }
        catch (Exception)
        {
            // Thua race (unique index UserId+MovieId) → bỏ entity vừa thêm, update bản ghi đã có.
            _watchHistoryRepository.Remove(created);
            existing = await _watchHistoryRepository.FindOneAsync(h => h.UserId == userId && h.MovieId == movieId);
            if (existing == null) throw;

            if (ApplyProgress(existing, progressSeconds, durationSeconds, isCompleted))
            {
                _watchHistoryRepository.Update(existing);
                await _watchHistoryRepository.SaveChangesAsync();
            }
        }
    }

    /// <summary>
    /// Gán tiến độ vào bản ghi. Trả false nếu request đến trễ/sai thứ tự
    /// (không hoàn thành, đến trong 2 giây sau lần ghi trước mà lùi tiến độ) → bỏ qua.
    /// </summary>
    private static bool ApplyProgress(WatchHistory h, int progressSeconds, int? durationSeconds, bool isCompleted)
    {
        var now = DateTime.UtcNow;
        if (!isCompleted && (now - h.WatchedAt).TotalSeconds < 2 && progressSeconds < h.ProgressSeconds)
            return false;

        h.ProgressSeconds = progressSeconds;
        h.ProgressMinutes = progressSeconds / 60;
        if (durationSeconds.HasValue) h.Duration = durationSeconds;
        h.IsCompleted = isCompleted;
        h.WatchedAt = now;
        return true;
    }

    public async Task<IEnumerable<WatchHistoryDTO>> GetWatchHistoryAsync(Guid userId, int limit = 20, CancellationToken cancellationToken = default)
    {
        limit = Math.Clamp(limit, 1, 100);
        var histories = (await _watchHistoryRepository.FindPageAsync(
            h => h.UserId == userId,
            h => h.WatchedAt,
            descending: true,
            limit, cancellationToken)).ToList();
        var movieIds = histories.Select(h => h.MovieId).Distinct().ToList();
        var movies = await _movieRepository.GetPagedAsync(new FilterMoviesDTO
        {
            Ids = movieIds,
            PageSize = movieIds.Count > 0 ? movieIds.Count : 1
        });

        var movieMap = movies.Items.ToDictionary(m => m.Id);

        return histories
            .Where(h => movieMap.ContainsKey(h.MovieId))
            .Select(h =>
            {
                var m = movieMap[h.MovieId];
                // Bản ghi cũ chỉ có phút (ProgressSeconds = 0) → suy ra giây từ phút.
                var seconds = h.ProgressSeconds > 0 ? h.ProgressSeconds : h.ProgressMinutes * 60;
                var duration = h.Duration is > 0 ? h.Duration : (m.Duration is > 0 ? m.Duration * 60 : null);
                return new WatchHistoryDTO
                {
                    Id = h.Id,
                    MovieId = m.Id,
                    MovieTitle = m.Title,
                    PosterUrl = m.PosterUrl,
                    WatchedAt = h.WatchedAt,
                    ProgressMinutes = h.ProgressMinutes,
                    ProgressSeconds = seconds,
                    Duration = duration,
                    ProgressPercentage = h.IsCompleted
                        ? 100
                        : duration is > 0 ? Math.Min(100, Math.Round(seconds * 100.0 / duration.Value, 1)) : 0,
                    IsCompleted = h.IsCompleted
                };
            })
            .OrderByDescending(h => h.WatchedAt)
            .ToList();
    }

    public async Task<bool> DeleteWatchHistoryAsync(Guid userId, Guid historyId)
    {
        var record = await _watchHistoryRepository.FindOneAsync(h => h.Id == historyId && h.UserId == userId);
        if (record == null) return false;

        _watchHistoryRepository.Remove(record);
        await _watchHistoryRepository.SaveChangesAsync();
        return true;
    }

    public async Task ClearWatchHistoryAsync(Guid userId)
    {
        var userRecords = await _watchHistoryRepository.FindAsync(h => h.UserId == userId);
        foreach (var record in userRecords) _watchHistoryRepository.Remove(record);
        await _watchHistoryRepository.SaveChangesAsync();
    }

    // ─── Private: Invalidate cache ────────────────────────────────────────────

    private async Task InvalidateMovieCachesAsync(Guid movieId, List<Guid> genreIds)
    {
        var keys = new List<string>
        {
            string.Format(MOVIE_CACHE_KEY, movieId),
            TRENDING_CACHE_KEY,
            AI_CONTEXTS_CACHE_KEY,
            AI_ALL_DTOS_CACHE_KEY
        };
        keys.AddRange(genreIds.Select(id => string.Format(GENRE_CACHE_KEY, id)));
        await _cacheService.RemoveManyAsync(keys.ToArray());
    }

    // ─── Private helpers ──────────────────────────────────────────────────────

    private async Task SaveGenresAsync(Guid movieId, List<Guid> genreIds)
    {
        foreach (var genreId in genreIds.Distinct())
        {
            var exists = await _movieGenreRepository.FindOneAsync(x => x.MovieId == movieId && x.GenreId == genreId);
            if (exists == null)
            {
                await _movieGenreRepository.AddAsync(new MovieGenre { MovieId = movieId, GenreId = genreId });
            }
        }
        await _movieGenreRepository.SaveChangesAsync();
    }

    private async Task ReplaceGenresAsync(Guid movieId, List<Guid> genreIds)
    {
        var old = (await _movieGenreRepository.FindAsync(x => x.MovieId == movieId)).ToList();
        foreach (var o in old) _movieGenreRepository.Remove(o);
        await _movieGenreRepository.SaveChangesAsync();

        foreach (var genreId in genreIds.Distinct())
        {
            await _movieGenreRepository.AddAsync(new MovieGenre { MovieId = movieId, GenreId = genreId });
        }
        await _movieGenreRepository.SaveChangesAsync();
    }

    private async Task ReplaceImagesByTypeAsync(Guid movieId, string imageType, List<ImportImageDTO> images)
    {
        var old = (await _imageRepository.FindAsync(i => i.MovieId == movieId && i.ImageType == imageType)).ToList();
        foreach (var o in old) _imageRepository.Remove(o);
        await _imageRepository.SaveChangesAsync();

        foreach (var img in images)
        {
            await _imageRepository.AddAsync(new MovieImage { MovieId = movieId, Url = img.Url, ImageType = imageType });
        }
        await _imageRepository.SaveChangesAsync();
    }

    private async Task SaveCastAsync(Guid movieId, List<ImportCastDTO> cast)
    {
        foreach (var c in cast)
        {
            var person = await UpsertPersonAsync(c.PersonId, c.TmdbPersonId, c.Name, c.ProfileUrl, c.Biography, c.Birthday, c.PlaceOfBirth);
            await SavePersonImagesAsync(person.Id, c.ProfileImages);

            var existing = await _castRepository.FindOneAsync(x => x.MovieId == movieId && x.PersonId == person.Id);
            if (existing == null)
            {
                await _castRepository.AddAsync(new MovieCast { MovieId = movieId, PersonId = person.Id, Character = c.Character, Order = c.Order });
            }
        }
        await _castRepository.SaveChangesAsync();
    }

    private async Task SaveDirectorAsync(Guid movieId, ImportDirectorDTO dto)
    {
        var person = await UpsertPersonAsync(dto.PersonId, dto.TmdbPersonId, dto.Name, dto.ProfileUrl, dto.Biography, dto.Birthday, dto.PlaceOfBirth);
        await SavePersonImagesAsync(person.Id, dto.ProfileImages);

        var existing = await _directorRepository.FindOneAsync(x => x.MovieId == movieId && x.PersonId == person.Id);
        if (existing == null)
        {
            await _directorRepository.AddAsync(new MovieDirector { MovieId = movieId, PersonId = person.Id });
            await _directorRepository.SaveChangesAsync();
        }
    }

    private async Task ReplaceCastAsync(Guid movieId, List<ImportCastDTO> cast)
    {
        var oldCasts = (await _castRepository.FindAsync(c => c.MovieId == movieId)).ToList();
        var oldPersonIds = oldCasts.Select(c => c.PersonId).Distinct().ToList();

        foreach (var old in oldCasts) _castRepository.Remove(old);
        await _castRepository.SaveChangesAsync();

        for (int i = 0; i < cast.Count; i++)
        {
            var c = cast[i];
            var person = await UpsertPersonAsync(c.PersonId, c.TmdbPersonId, c.Name, c.ProfileUrl, c.Biography, c.Birthday, c.PlaceOfBirth);

            if (c.ProfileImages?.Count > 0) await SavePersonImagesAsync(person.Id, c.ProfileImages);

            await _castRepository.AddAsync(new MovieCast
            {
                MovieId = movieId,
                PersonId = person.Id,
                Character = c.Character,
                Order = c.Order != 0 ? c.Order : i
            });
        }
        await _castRepository.SaveChangesAsync();
        await CleanupOrphanPersonsAsync(oldPersonIds);
    }

    private async Task ReplaceDirectorAsync(Guid movieId, ImportDirectorDTO director)
    {
        var oldDirectors = (await _directorRepository.FindAsync(d => d.MovieId == movieId)).ToList();
        var oldPersonIds = oldDirectors.Select(d => d.PersonId).Distinct().ToList();

        foreach (var old in oldDirectors) _directorRepository.Remove(old);
        await _directorRepository.SaveChangesAsync();

        if (!string.IsNullOrWhiteSpace(director.Name))
        {
            var person = await UpsertPersonAsync(director.PersonId, director.TmdbPersonId, director.Name, director.ProfileUrl, director.Biography, director.Birthday, director.PlaceOfBirth);
            if (director.ProfileImages?.Count > 0) await SavePersonImagesAsync(person.Id, director.ProfileImages);

            await _directorRepository.AddAsync(new MovieDirector { MovieId = movieId, PersonId = person.Id });
            await _directorRepository.SaveChangesAsync();
        }

        await CleanupOrphanPersonsAsync(oldPersonIds);
    }

    private async Task CleanupOrphanPersonsAsync(IEnumerable<Guid> personIds)
    {
        foreach (var personId in personIds.Distinct())
        {
            var stillInCast = await _castRepository.FindOneAsync(c => c.PersonId == personId);
            var stillInDir = await _directorRepository.FindOneAsync(d => d.PersonId == personId);

            if (stillInCast == null && stillInDir == null)
            {
                var person = await _personRepository.GetByIdAsync(personId);
                if (person != null)
                {
                    _personRepository.Remove(person);
                    await _personRepository.SaveChangesAsync();
                }
            }
        }
    }

    private async Task SaveImagesAsync(Guid movieId, List<ImportImageDTO> images)
    {
        foreach (var img in images)
        {
            await _imageRepository.AddAsync(new MovieImage { MovieId = movieId, Url = img.Url, ImageType = img.ImageType });
        }
        await _imageRepository.SaveChangesAsync();
    }

    private async Task SaveTrailersAsync(Guid movieId, List<ImportTrailerDTO> trailers)
    {
        foreach (var t in trailers)
        {
            await _videoRepository.AddAsync(new MovieVideo
            {
                MovieId = movieId,
                VideoUrl = t.YoutubeUrl,
                VideoType = "trailer",
                Quality = t.Name,
                IsPublished = true
            });
        }
        await _videoRepository.SaveChangesAsync();
    }

    private async Task<Person> UpsertPersonAsync(Guid? personId, int? tmdbPersonId, string name, string? profileUrl, string? biography, string? birthday, string? placeOfBirth)
    {
        Person? person = personId.HasValue ? await _personRepository.GetByIdAsync(personId.Value) : null;
        person ??= tmdbPersonId.HasValue ? await _personRepository.FindOneAsync(p => p.TmdbPersonId == tmdbPersonId) : null;
        person ??= await _personRepository.FindOneAsync(p => p.Name.ToLower() == name.Trim().ToLower());

        if (person == null)
        {
            person = new Person
            {
                TmdbPersonId = tmdbPersonId, Name = name, ProfileUrl = profileUrl,
                Biography = biography, Birthday = birthday, PlaceOfBirth = placeOfBirth
            };
            await _personRepository.AddAsync(person);
            await _personRepository.SaveChangesAsync();
        }
        else
        {
            bool changed = false;
            if (!person.TmdbPersonId.HasValue && tmdbPersonId.HasValue) { person.TmdbPersonId = tmdbPersonId; changed = true; }
            if (string.IsNullOrEmpty(person.Biography) && !string.IsNullOrEmpty(biography)) { person.Biography = biography; changed = true; }
            if (string.IsNullOrEmpty(person.Birthday) && !string.IsNullOrEmpty(birthday)) { person.Birthday = birthday; changed = true; }
            if (string.IsNullOrEmpty(person.PlaceOfBirth) && !string.IsNullOrEmpty(placeOfBirth)) { person.PlaceOfBirth = placeOfBirth; changed = true; }
            if (string.IsNullOrEmpty(person.ProfileUrl) && !string.IsNullOrEmpty(profileUrl)) { person.ProfileUrl = profileUrl; changed = true; }

            if (changed)
            {
                _personRepository.Update(person);
                await _personRepository.SaveChangesAsync();
            }
        }

        return person;
    }

    private async Task SavePersonImagesAsync(Guid personId, List<string> imageUrls)
    {
        var existing = await _personImageRepository.FindAsync(i => i.PersonId == personId);
        var existingUrls = existing.Select(i => i.Url).ToHashSet();

        foreach (var url in imageUrls.Where(u => !string.IsNullOrEmpty(u) && !existingUrls.Contains(u)))
        {
            await _personImageRepository.AddAsync(new PersonImage { PersonId = personId, Url = url });
        }
        await _personImageRepository.SaveChangesAsync();
    }

    public async Task<IEnumerable<string>> GetPersonImagesAsync(Guid personId)
    {
        var images = await _personImageRepository.FindAsync(i => i.PersonId == personId);
        return images.Select(i => i.Url).ToList();
    }

    private static string? ExtractYoutubeKey(string url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var v = System.Text.RegularExpressions.Regex.Match(url, @"[?&]v=([a-zA-Z0-9_-]{11})");
        if (v.Success) return v.Groups[1].Value;
        var s = System.Text.RegularExpressions.Regex.Match(url, @"youtu\.be/([a-zA-Z0-9_-]{11})");
        return s.Success ? s.Groups[1].Value : null;
    }

    private static string? ExtractCloudinaryPublicId(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        if (url.Contains("youtube.com") || url.Contains("youtu.be")) return null;
        if (!url.Contains("cloudinary.com")) return null;

        var match = System.Text.RegularExpressions.Regex.Match(url, @"/upload/(?:v\d+/)?(.+?)(?:\.[^./]+)?$");
        return match.Success ? match.Groups[1].Value : null;
    }

    private static MovieDTO MapToDTO(Movie m) => new()
    {
        Id = m.Id,
        Title = m.Title,
        Description = m.Description,
        ReleaseDate = m.ReleaseDate,
        PosterUrl = m.PosterUrl,
        BackdropUrl = m.BackdropUrl,
        Duration = m.Duration,
        Rating = m.ImdbRating,
        OriginCountry = m.OriginCountry,
        IsPremium = m.IsPremium,
        IsUpcoming = m.ReleaseDate.HasValue && m.ReleaseDate.Value > DateTime.UtcNow,
        Genres = m.MovieGenres?.Select(g => g.Genre?.Name ?? "").Where(n => n != "").ToList() ?? new(),
        Videos = m.MovieVideos?.Select(v => new MovieVideoDTO
        {
            Id = v.Id,
            // Chỉ trailer mới trả URL công khai; video chính phải phát qua /api/playback/movie/{id} (có kiểm tra Premium)
            VideoUrl = (v.VideoType == "trailer" || v.VideoType == "trailer_upload") ? v.VideoUrl : string.Empty,
            VideoType = v.VideoType,
            Duration = v.Duration,
            Quality = v.Quality,
            HasVideo = !string.IsNullOrEmpty(v.VideoUrl) || !string.IsNullOrEmpty(v.PublicId)
        }).ToList() ?? new(),
        TrailerKey = m.MovieVideos?.Where(v => v.VideoType == "trailer" && !string.IsNullOrEmpty(v.VideoUrl)).Select(v => ExtractYoutubeKey(v.VideoUrl)).FirstOrDefault(k => k != null),
        TrailerVideoUrl = m.MovieVideos?.Where(v => v.VideoType == "trailer_upload" && !string.IsNullOrEmpty(v.VideoUrl)).Select(v => v.VideoUrl).FirstOrDefault(),
        Cast = m.MovieCasts?.OrderBy(c => c.Order).Where(c => c.Person != null).Take(6).Select(c => new MovieCastDTO
        {
            PersonId = c.Person!.Id, Name = c.Person.Name, Character = c.Character, Order = c.Order, ProfileUrl = c.Person.ProfileUrl,
            TmdbPersonId = c.Person.TmdbPersonId, Biography = c.Person.Biography, Birthday = c.Person.Birthday,
            PlaceOfBirth = c.Person.PlaceOfBirth, ProfileImages = c.Person.Images.OrderByDescending(i => i.CreatedAt).Select(i => i.Url).ToList()
        }).ToList() ?? new(),
        Director = m.MovieDirectors?.Select(d => d.Person?.Name).FirstOrDefault(),
        DirectorDetail = m.MovieDirectors?.Where(d => d.Person != null).Select(d => new PersonDetailDTO
        {
            PersonId = d.Person!.Id, Name = d.Person.Name, ProfileUrl = d.Person.ProfileUrl, TmdbPersonId = d.Person.TmdbPersonId,
            Biography = d.Person.Biography, Birthday = d.Person.Birthday, PlaceOfBirth = d.Person.PlaceOfBirth,
            ProfileImages = d.Person.Images.OrderByDescending(i => i.CreatedAt).Select(i => i.Url).ToList()
        }).FirstOrDefault(),
        Images = m.MovieImages?.Select(i => new MovieImageDTO { Id = i.Id, Url = i.Url, ImageType = i.ImageType }).ToList() ?? new()
    };

    private static TrendingMovieDTO MapToTrendingDTO(Movie m)
    {
        var base_ = MapToDTO(m);
        return new TrendingMovieDTO
        {
            Id = base_.Id, Title = base_.Title, Description = base_.Description, ReleaseDate = base_.ReleaseDate,
            PosterUrl = base_.PosterUrl, BackdropUrl = base_.BackdropUrl, Duration = base_.Duration,
            Rating = base_.Rating, OriginCountry = base_.OriginCountry, IsPremium = base_.IsPremium,
            IsUpcoming = base_.IsUpcoming, Genres = base_.Genres, Videos = base_.Videos,
            TrailerKey = base_.TrailerKey, TrailerVideoUrl = base_.TrailerVideoUrl, Cast = base_.Cast,
            Images = base_.Images, Director = base_.Director, DirectorDetail = base_.DirectorDetail,
            TrendingRank = 0, Views7d = 0, Views30d = 0, TrendingScore = 0
        };
    }
}
