using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Models;
using Microsoft.EntityFrameworkCore;
using Lingarr.Server.Models.Api;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Sync;
using Lingarr.Server.Interfaces.Services.Integration;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Core.Interfaces;
using Lingarr.Server.Models.Sync;
using Lingarr.Server.Services.Media;

namespace Lingarr.Server.Services;

public class MediaService : IMediaService
{
    private readonly LingarrDbContext _dbContext;
    private readonly ISubtitleService _subtitleService;
    private readonly ISonarrService _sonarrService;
    private readonly IShowSyncService _showSyncService;
    private readonly IRadarrService _radarrService;
    private readonly IMovieSyncService _movieSyncService;
    private readonly IMediaSubtitleProcessor _mediaSubtitleProcessor;
    private readonly IInstanceConfigService _instanceConfigService;
    private readonly ILogger<MediaService> _logger;

    public MediaService(LingarrDbContext dbContext, 
        ISubtitleService subtitleService,
        ISonarrService sonarrService,
        IShowSyncService showSyncService,
        IRadarrService radarrService,
        IMovieSyncService movieSyncService,
        IMediaSubtitleProcessor mediaSubtitleProcessor,
        IInstanceConfigService instanceConfigService,
        ILogger<MediaService> logger)
    {
        _dbContext = dbContext;
        _subtitleService = subtitleService;
        _sonarrService = sonarrService;
        _showSyncService = showSyncService;
        _radarrService = radarrService;
        _movieSyncService = movieSyncService;
        _mediaSubtitleProcessor = mediaSubtitleProcessor;
        _instanceConfigService = instanceConfigService;
        _logger = logger;
    }
    
    /// <inheritdoc />
    public async Task<PagedResult<MovieResponse>> GetMovies(
        string? searchQuery,
        string? orderBy,
        bool ascending,
        int pageNumber,
        int pageSize,
        LibraryFilter filter = LibraryFilter.All)
    {
        var query = _dbContext.Movies
            .Include(m => m.Images)
            .AsSplitQuery()
            .AsQueryable()
            .WhereMatches(filter);

        if (!string.IsNullOrEmpty(searchQuery))
        {
            var term = searchQuery.ToLowerInvariant();
            query = query.Where(m => m.Title.ToLower().Contains(term));
        }

        query = orderBy switch
        {
            "Id" => ascending ? query.OrderBy(m => m.Id) : query.OrderByDescending(m => m.Id),
            "Title" => ascending ? query.OrderBy(m => m.Title) : query.OrderByDescending(m => m.Title),
            "DateAdded" => ascending ? query.OrderBy(m => m.DateAdded) : query.OrderByDescending(m => m.DateAdded),
            _ => ascending ? query.OrderBy(m => m.Title) : query.OrderByDescending(m => m.Title)
        };

        var totalCount = await query.CountAsync();
        var movies = await query
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        var results = await Task.WhenAll(movies.Select(ToResponse));
        var enrichedMovies = results.Where(m => m != null).Cast<MovieResponse>().ToList();

        return new PagedResult<MovieResponse>
        {
            Items = enrichedMovies,
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    /// <inheritdoc />
    public async Task<MovieResponse?> GetMovie(int id)
    {
        var movie = await _dbContext.Movies
            .AsNoTracking()
            .Include(m => m.Images)
            .FirstOrDefaultAsync(m => m.Id == id);

        return movie == null ? null : await ToResponse(movie);
    }

    /// <summary>
    /// Describes a movie together with the subtitle files found next to it. A movie without a
    /// folder cannot be shown, so it has no response.
    /// </summary>
    private async Task<MovieResponse?> ToResponse(Movie movie)
    {
        if (movie.Path == null)
        {
            return null;
        }

        return new MovieResponse
        {
            Id = movie.Id,
            RadarrId = movie.RadarrId,
            SourceInstanceId = movie.SourceInstanceId,
            Title = movie.Title,
            FileName = movie.FileName ?? string.Empty,
            Path = movie.Path,
            DateAdded = movie.DateAdded,
            Images = movie.Images,
            Subtitles = await _subtitleService.GetAllSubtitles(movie.Path),
            ExcludeFromTranslation = movie.ExcludeFromTranslation,
            TranslationAgeThreshold = movie.TranslationAgeThreshold,
            IsPriority = movie.IsPriority,
            PriorityDate = movie.PriorityDate,
            TranslationState = (int)movie.TranslationState
        };
    }

    /// <inheritdoc />
    public async Task<LibraryCounts> GetMovieCounts()
    {
        var movies = _dbContext.Movies.AsNoTracking();

        var all = await movies.CountAsync();
        var excluded = await movies.CountAsync(movie => movie.ExcludeFromTranslation);
        var countByState = await movies
            .WhereNotMissing()
            .GroupBy(movie => movie.TranslationState)
            .Select(group => new { State = group.Key, Count = group.Count() })
            .ToDictionaryAsync(group => group.State, group => group.Count);

        return LibraryFilters.CountsFrom(countByState, all, excluded);
    }

    /// <inheritdoc />
    public async Task<int> GetMovieIdOrSyncFromRadarrMovieId(int movieId, string? sourceInstanceId = null)
    {
        var instanceId = sourceInstanceId ?? "default";
        
        var query = _dbContext.Movies.Where(s => s.RadarrId == movieId && s.SourceInstanceId == instanceId);
        var movie = await query.FirstOrDefaultAsync();
        if (movie != null)
        {
            return movie.Id;
        }

        // Movie not found, maybe out of sync.
        // Sync the movie from the correct instance
        try
        {
            var config = await _instanceConfigService.GetRadarrConfig(instanceId);
            
            if (config == null)
            {
                _logger.LogWarning("No Radarr instance config found for instanceId '{InstanceId}'", instanceId);
                return 0;
            }
            
            var movieFetched = await _radarrService.GetMovie(movieId, config.Url, config.ApiKey);
            if (movieFetched == null)
            {
                // Unknown movie
                return 0;
            }

            var movieEntity = await _movieSyncService.SyncMovie(movieFetched, instanceId);
            if (movieEntity == null)
            {
                // Movie had no file
                return 0;
            }
            
            return movieEntity.Id;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // Movie doesn't exist in Radarr
            _logger.LogWarning("Movie with Radarr ID {MovieId} not found in instance '{InstanceId}' (404)", 
                movieId, instanceId);
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch or sync movie with Radarr ID {MovieId} from instance '{InstanceId}'", 
                movieId, instanceId);
            return 0;
        }
    }

    /// <inheritdoc />
    public async Task<int> GetEpisodeIdOrSyncFromSonarrEpisodeId(int episodeNumber, string? sourceInstanceId = null)
    {
        var instanceId = sourceInstanceId ?? "default";
        
        var query = _dbContext.Episodes
            .Include(e => e.Season)
            .ThenInclude(s => s.Show)
            .Where(e => e.SonarrId == episodeNumber && e.SourceInstanceId == instanceId);
        
        var episode = await query.FirstOrDefaultAsync();
        if (episode != null)
        {
            return episode.Id;
        }

        // Episode not found, maybe out of sync.
        // Sync the show from the correct instance
        try
        {
            var config = await _instanceConfigService.GetSonarrConfig(instanceId);
            
            if (config == null)
            {
                _logger.LogWarning("No Sonarr instance config found for instanceId '{InstanceId}'", instanceId);
                return 0;
            }
            
            var episodeFetched = await _sonarrService.GetEpisode(episodeNumber, config.Url, config.ApiKey);
            if (episodeFetched == null)
            {
                // Unknown episode
                return 0;
            }

            if (episodeFetched.Show == null)
            {
                // Show not found with episode
                return 0;
            }

            var show = await _showSyncService.SyncShow(episodeFetched.Show, instanceId);
            // Find the episode id or return 0 if not found
            if (show == null)
            {
                _logger.LogWarning("Show sync returned null for episode {EpisodeId}", episodeNumber);
                return 0;
            }
            return show.Seasons
                .SelectMany(s => s.Episodes)
                .FirstOrDefault(e => e.SonarrId == episodeNumber && e.SourceInstanceId == instanceId)?.Id ?? 0;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // Episode doesn't exist in Sonarr
            _logger.LogWarning("Episode with Sonarr ID {EpisodeId} not found in instance '{InstanceId}' (404)", 
                episodeNumber, instanceId);
            try
            {
                // Attempt a more comprehensive resync of all shows in case the Sonarr ID is stale
                _logger.LogInformation("Sonarr episode {EpisodeId} returned 404 — attempting full show resync as a fallback.", episodeNumber);
                
                var instanceConfig = await _instanceConfigService.GetSonarrConfig(instanceId);
                if (instanceConfig == null)
                {
                    _logger.LogWarning("Could not find Sonarr instance config for {InstanceId}, skipping fallback sync", instanceId);
                    return 0;
                }
                
                var shows = await _sonarrService.GetShows(instanceConfig.Url, instanceConfig.ApiKey);
                if (shows != null && shows.Any())
                {
                    var showsWithInstanceId = shows.Select(s => (s, instanceId)).ToList();
                    await _showSyncService.SyncShows(showsWithInstanceId);
                    var matchedEpisode = await _dbContext.Episodes
                        .Where(e => e.SonarrId == episodeNumber && e.SourceInstanceId == instanceId)
                        .FirstOrDefaultAsync();
                    if (matchedEpisode != null)
                    {
                        return matchedEpisode.Id;
                    }
                }
            }
            catch (Exception syncEx)
            {
                _logger.LogWarning(syncEx, "Resync attempt after Sonarr 404 failed for episode {EpisodeId}", episodeNumber);
            }
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to fetch or sync episode with Sonarr ID {EpisodeId} from instance '{InstanceId}'", 
                episodeNumber, instanceId);
            return 0;
        }
    }

    /// <inheritdoc />
    public async Task<EpisodeRefreshResult?> RefreshEpisodeFromSonarrEpisodeId(int sonarrEpisodeId, string? sourceInstanceId = null)
    {
        var instanceId = sourceInstanceId ?? "default";

        try
        {
            var config = await _instanceConfigService.GetSonarrConfig(instanceId);

            if (config == null)
            {
                _logger.LogWarning("No Sonarr instance config found for instanceId '{InstanceId}'", instanceId);
                return null;
            }

            var episodeFetched = await _sonarrService.GetEpisode(sonarrEpisodeId, config.Url, config.ApiKey);
            if (episodeFetched == null)
            {
                return null;
            }

            if (!episodeFetched.HasFile)
            {
                _logger.LogInformation(
                    "Skipping targeted refresh for Sonarr episode {EpisodeId} from instance '{InstanceId}' because it has no file",
                    sonarrEpisodeId,
                    instanceId);
                return null;
            }

            if (episodeFetched.Show == null)
            {
                _logger.LogWarning(
                    "Skipping targeted refresh for Sonarr episode {EpisodeId} from instance '{InstanceId}' because series payload is missing",
                    sonarrEpisodeId,
                    instanceId);
                return null;
            }

            return await _showSyncService.SyncEpisode(episodeFetched, instanceId);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _logger.LogWarning(
                "Episode with Sonarr ID {EpisodeId} not found in instance '{InstanceId}' during targeted refresh (404)",
                sonarrEpisodeId,
                instanceId);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to refresh episode with Sonarr ID {EpisodeId} from instance '{InstanceId}'",
                sonarrEpisodeId,
                instanceId);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<MovieRefreshResult?> RefreshMovieFromRadarrMovieId(int radarrMovieId, string? sourceInstanceId = null)
    {
        var instanceId = sourceInstanceId ?? "default";

        try
        {
            var config = await _instanceConfigService.GetRadarrConfig(instanceId);

            if (config == null)
            {
                _logger.LogWarning("No Radarr instance config found for instanceId '{InstanceId}'", instanceId);
                return null;
            }

            var movieFetched = await _radarrService.GetMovie(radarrMovieId, config.Url, config.ApiKey);
            if (movieFetched == null)
            {
                return null;
            }

            if (!movieFetched.HasFile)
            {
                _logger.LogInformation(
                    "Skipping targeted refresh for Radarr movie {MovieId} from instance '{InstanceId}' because it has no file",
                    radarrMovieId,
                    instanceId);
                return null;
            }

            // Capture old state before syncing (no-tracking to avoid conflict with SyncMovie)
            var existingMovie = await _dbContext.Movies
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.RadarrId == radarrMovieId && m.SourceInstanceId == instanceId);
            var oldPath = existingMovie?.Path;
            var oldFileName = existingMovie?.FileName;

            var syncedMovie = await _movieSyncService.SyncMovie(movieFetched, instanceId);
            if (syncedMovie == null)
            {
                return null;
            }

            var fileChanged = oldPath != syncedMovie.Path || oldFileName != syncedMovie.FileName;

            return new MovieRefreshResult(
                syncedMovie.Id,
                fileChanged,
                oldFileName,
                syncedMovie.FileName,
                syncedMovie.IndexedAt);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _logger.LogWarning(
                "Movie with Radarr ID {MovieId} not found in instance '{InstanceId}' during targeted refresh (404)",
                radarrMovieId,
                instanceId);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "Failed to refresh movie with Radarr ID {MovieId} from instance '{InstanceId}'",
                radarrMovieId,
                instanceId);
            return null;
        }
    }

    /// <inheritdoc />
    public async Task<PagedResult<ShowResponse>> GetShows(
        string? searchQuery,
        string? orderBy,
        bool ascending,
        int pageNumber,
        int pageSize,
        LibraryFilter filter = LibraryFilter.All)
    {
        var rollUps = await _dbContext.Episodes.RollUpByShowAsync();

        var query = _dbContext.Shows
            .AsNoTracking()
            .Include(s => s.Images)
            .AsSplitQuery()
            .AsQueryable()
            .WhereMatches(filter, rollUps);

        if (!string.IsNullOrEmpty(searchQuery))
        {
            var term = searchQuery.ToLowerInvariant();
            query = query.Where(s => s.Title.ToLower().Contains(term));
        }

        query = orderBy switch
        {
            "Id" => ascending ? query.OrderBy(s => s.Id) : query.OrderByDescending(s => s.Id),
            "Title" => ascending ? query.OrderBy(s => s.Title) : query.OrderByDescending(s => s.Title),
            "DateAdded" => ascending ? query.OrderBy(s => s.DateAdded) : query.OrderByDescending(s => s.DateAdded),
            _ => ascending ? query.OrderBy(s => s.Title) : query.OrderByDescending(s => s.Title)
        };

        var totalCount = await query.CountAsync();
        var shows = await query
            .Skip((pageNumber - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync();

        return new PagedResult<ShowResponse>
        {
            Items = shows
                .Select(show => ToResponse(show, rollUps.GetValueOrDefault(show.Id, ShowRollUp.None)))
                .ToList(),
            TotalCount = totalCount,
            PageNumber = pageNumber,
            PageSize = pageSize
        };
    }

    /// <inheritdoc />
    public async Task<ShowDetailResponse?> GetShow(int id)
    {
        var show = await _dbContext.Shows
            .AsNoTracking()
            .Include(s => s.Images)
            .Include(s => s.Seasons)
            .ThenInclude(season => season.Episodes)
            .AsSplitQuery()
            .FirstOrDefaultAsync(s => s.Id == id);

        if (show == null)
        {
            return null;
        }

        // Episodes Sonarr reported missing are left out here as they are in the roll-up.
        var seasons = show.Seasons
            .OrderBy(season => season.SeasonNumber)
            .ThenBy(season => season.Id)
            .Select(season => ToResponse(season, season.Episodes.Where(episode => episode.MissingSince == null)))
            .ToList();
        var rollUp = ShowRollUp.Of(seasons.SelectMany(season => season.Episodes)
            .Select(episode => (TranslationState)episode.TranslationState));

        return new ShowDetailResponse(ToResponse(show, rollUp)) { Seasons = seasons };
    }

    /// <inheritdoc />
    public async Task<LibraryCounts> GetShowCounts()
    {
        var shows = _dbContext.Shows.AsNoTracking();
        var rollUps = await _dbContext.Episodes.RollUpByShowAsync();

        var all = await shows.CountAsync();
        var excluded = await shows.CountAsync(show => show.ExcludeFromTranslation);
        var showsByState = rollUps.Values
            .GroupBy(rollUp => rollUp.State)
            .ToDictionary(group => group.Key, group => group.Count());

        return LibraryFilters.CountsFrom(showsByState, all, excluded);
    }

    private static ShowResponse ToResponse(Show show, ShowRollUp rollUp) => new()
    {
        Id = show.Id,
        SonarrId = show.SonarrId,
        SourceInstanceId = show.SourceInstanceId,
        Title = show.Title,
        Path = show.Path,
        DateAdded = show.DateAdded,
        Images = show.Images.Select(image => new ImageResponse(image.Id, image.Type, image.Path)).ToList(),
        ExcludeFromTranslation = show.ExcludeFromTranslation,
        TranslationAgeThreshold = show.TranslationAgeThreshold,
        IsPriority = show.IsPriority,
        PriorityDate = show.PriorityDate,
        TranslationState = (int)rollUp.State,
        EpisodeCount = rollUp.EpisodeCount,
        TranslatedCount = rollUp.TranslatedCount
    };

    private static SeasonResponse ToResponse(Season season, IEnumerable<Episode> episodes)
    {
        var present = episodes.OrderBy(episode => episode.EpisodeNumber).ThenBy(episode => episode.Id).ToList();
        var rollUp = ShowRollUp.Of(present.Select(episode => episode.TranslationState));

        return new SeasonResponse
        {
            Id = season.Id,
            SeasonNumber = season.SeasonNumber,
            Path = season.Path,
            ExcludeFromTranslation = season.ExcludeFromTranslation,
            TranslationState = (int)rollUp.State,
            EpisodeCount = rollUp.EpisodeCount,
            TranslatedCount = rollUp.TranslatedCount,
            Episodes = present.Select(episode => new EpisodeResponse
            {
                Id = episode.Id,
                EpisodeNumber = episode.EpisodeNumber,
                Title = episode.Title,
                FileName = episode.FileName,
                Path = episode.Path,
                ExcludeFromTranslation = episode.ExcludeFromTranslation,
                TranslationState = (int)episode.TranslationState
            }).ToList()
        };
    }

    /// <inheritdoc />
    public async Task<bool> Exclude(
        MediaType mediaType,
        int id)
    {
        try
        {
            switch (mediaType)
            {
                case MediaType.Movie:
                    var movie = await _dbContext.Movies.FindAsync(id);
                    if (movie != null)
                    {
                        movie.ExcludeFromTranslation = !movie.ExcludeFromTranslation;
                        await _dbContext.SaveChangesAsync();
                        return true;
                    }
                    break;

                case MediaType.Show:
                    var show = await _dbContext.Shows.FindAsync(id);
                    if (show != null)
                    {
                        show.ExcludeFromTranslation = !show.ExcludeFromTranslation;
                        await _dbContext.SaveChangesAsync();
                        return true;
                    }
                    break;

                case MediaType.Season:
                    var season = await _dbContext.Seasons.FindAsync(id);
                    if (season != null)
                    {
                        season.ExcludeFromTranslation = !season.ExcludeFromTranslation;
                        await _dbContext.SaveChangesAsync();
                        return true;
                    }
                    break;

                case MediaType.Episode:
                    var episode = await _dbContext.Episodes.FindAsync(id);
                    if (episode != null)
                    {
                        episode.ExcludeFromTranslation = !episode.ExcludeFromTranslation;
                        await _dbContext.SaveChangesAsync();
                        return true;
                    }
                    break;

                default:
                    _logger.LogWarning("Unsupported media type: {MediaType}", mediaType);
                    return false;
            }

            _logger.LogWarning("Media item not found. Type: {MediaType}, Id: {Id}", mediaType, id);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error excluding media item. Type: {MediaType}, Id: {Id}", mediaType, id);
            return false;
        }
    }
    
    /// <inheritdoc />
    public async Task<bool> Threshold(
        MediaType mediaType,
        int id,
        int? hours)
    {
        try
        {
            switch (mediaType)
            {
                case MediaType.Movie:
                    var movie = await _dbContext.Movies.FindAsync(id);
                    if (movie != null)
                    {
                        movie.TranslationAgeThreshold = hours;
                        await _dbContext.SaveChangesAsync();
                        return true;
                    }
                    break;

                case MediaType.Show:
                    var show = await _dbContext.Shows.FindAsync(id);
                    if (show != null)
                    {
                        show.TranslationAgeThreshold = hours;
                        await _dbContext.SaveChangesAsync();
                        return true;
                    }
                    break;
                
                default:
                    _logger.LogWarning("Unsupported media type: {MediaType}", mediaType);
                    return false;
            }

            _logger.LogWarning("Media item not found. Type: {MediaType}, Id: {Id}", mediaType, id);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error updating threshold for media item. Type: {MediaType}, Id: {Id}", mediaType, id);
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<bool> TogglePriority(
        MediaType mediaType,
        int id)
    {
        try
        {
            switch (mediaType)
            {
                case MediaType.Movie:
                    var movie = await _dbContext.Movies.FindAsync(id);
                    if (movie != null)
                    {
                        movie.IsPriority = !movie.IsPriority;
                        movie.PriorityDate = movie.IsPriority ? DateTime.UtcNow : null;
                        await _dbContext.SaveChangesAsync();
                        return true;
                    }
                    break;

                case MediaType.Show:
                    var show = await _dbContext.Shows.FindAsync(id);
                    if (show != null)
                    {
                        show.IsPriority = !show.IsPriority;
                        show.PriorityDate = show.IsPriority ? DateTime.UtcNow : null;
                        await _dbContext.SaveChangesAsync();
                        return true;
                    }
                    break;

                default:
                    _logger.LogWarning("Unsupported media type for priority toggle: {MediaType}", mediaType);
                    return false;
            }

            _logger.LogWarning("Media item not found for priority toggle. Type: {MediaType}, Id: {Id}", mediaType, id);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error toggling priority for media item. Type: {MediaType}, Id: {Id}", mediaType, id);
            return false;
        }
    }
    /// <inheritdoc />
    public async Task<int> IntegrityCheck(
        MediaType mediaType,
        int id)
    {
        try
        {
            IMedia? media = null;
            switch (mediaType)
            {
                case MediaType.Movie:
                    media = await _dbContext.Movies.FindAsync(id);
                    break;
                case MediaType.Episode:
                    media = await _dbContext.Episodes.FindAsync(id);
                    break;
                default:
                    _logger.LogWarning("Unsupported media type for integrity check: {MediaType}", mediaType);
                    return 0;
            }

            if (media != null)
            {
                 // forceProcess: true (skip hash), forceTranslation: false (validate integrity, don't force all targets)
                 return await _mediaSubtitleProcessor.ProcessMediaForceAsync((IMedia)media, mediaType, forceProcess: true, forceTranslation: false);
            }

            _logger.LogWarning("Media item not found for integrity check. Type: {MediaType}, Id: {Id}", mediaType, id);
            return 0;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error performing integrity check for media item. Type: {MediaType}, Id: {Id}", mediaType, id);
            return 0;
        }
    }
}
