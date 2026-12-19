using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Core.Interfaces;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services.Subtitle;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lingarr.Server.Services;

/// <summary>
/// Manages translation state for media items.
/// Provides efficient querying for items needing translation work.
/// </summary>
public class MediaStateService : IMediaStateService
{
    private readonly LingarrDbContext _dbContext;
    private readonly ISettingService _settingService;
    private readonly ISubtitleService _subtitleService;
    private readonly ISourceSubtitleSnapshotService _sourceSubtitleSnapshotService;
    private readonly ISubtitleSourceSelectionService _subtitleSourceSelectionService;
    private readonly IMediaDurationProvider? _mediaDurationProvider;
    private readonly IEmbeddedSubtitleCacheService _embeddedSubtitleCacheService;
    private readonly ILogger<MediaStateService> _logger;

    public MediaStateService(
        LingarrDbContext dbContext,
        ISettingService settingService,
        ISubtitleService subtitleService,
        ISourceSubtitleSnapshotService sourceSubtitleSnapshotService,
        IEmbeddedSubtitleCacheService embeddedSubtitleCacheService,
        ILogger<MediaStateService> logger,
        ISubtitleSourceSelectionService? subtitleSourceSelectionService = null,
        IMediaDurationProvider? mediaDurationProvider = null)
    {
        _dbContext = dbContext;
        _settingService = settingService;
        _subtitleService = subtitleService;
        _sourceSubtitleSnapshotService = sourceSubtitleSnapshotService;
        _embeddedSubtitleCacheService = embeddedSubtitleCacheService;
        _subtitleSourceSelectionService = subtitleSourceSelectionService ??
            new SubtitleSourceSelectionService(
                subtitleService,
                NullLogger<SubtitleSourceSelectionService>.Instance);
        _mediaDurationProvider = mediaDurationProvider;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<TranslationState> UpdateStateAsync(IMedia media, MediaType mediaType, bool saveChanges = true)
    {
        var currentVersion = await GetSettingsVersionAsync();
        
        // Get the actual entity for updating
        Movie? movie = null;
        Episode? episode = null;
        
        if (mediaType == MediaType.Movie)
        {
            movie = await _dbContext.Movies
                .Include(m => m.EmbeddedSubtitles)
                .FirstOrDefaultAsync(m => m.Id == media.Id);
            if (movie == null) return TranslationState.Unknown;
        }
        else
        {
            episode = await _dbContext.Episodes
                .Include(e => e.EmbeddedSubtitles)
                .Include(e => e.Season)
                .ThenInclude(s => s.Show)
                .FirstOrDefaultAsync(e => e.Id == media.Id);
            if (episode == null) return TranslationState.Unknown;
        }
    
        var state = await ComputeStateAsync(
            movie as IMedia ?? episode!, 
            mediaType,
            movie?.EmbeddedSubtitles ?? episode!.EmbeddedSubtitles,
            movie?.ExcludeFromTranslation ?? episode!.ExcludeFromTranslation,
            episode?.Season?.ExcludeFromTranslation ?? false,
            episode?.Season?.Show?.ExcludeFromTranslation ?? false,
            isFinishedWithTheseSettings:
                (movie?.TranslationState ?? episode!.TranslationState) == TranslationState.Complete &&
                (movie?.StateSettingsVersion ?? episode!.StateSettingsVersion) == currentVersion);
    
        // Update entity
        if (movie != null)
        {
            movie.TranslationState = state;
            movie.StateSettingsVersion = currentVersion;
        }
        else if (episode != null)
        {
            episode.TranslationState = state;
            episode.StateSettingsVersion = currentVersion;
        }
    
        if (saveChanges)
        {
            await _dbContext.SaveChangesAsync();
        }
        
        _logger.LogDebug(
            "Updated state for {Type} {Id} ({Title}): {State}",
            mediaType, media.Id, media.Title, state);

        return state;
    }

    private async Task<TranslationState> ComputeStateAsync(
        IMedia media,
        MediaType mediaType,
        List<EmbeddedSubtitle> embeddedSubtitles,
        bool mediaExcluded,
        bool seasonExcluded,
        bool showExcluded,
        bool isFinishedWithTheseSettings)
    {
        // 1. Check exclusions
        if (mediaExcluded || seasonExcluded || showExcluded)
        {
            return TranslationState.NotApplicable;
        }

        // 2. Get configured languages
        var sourceLanguages = await GetConfiguredLanguages(SettingKeys.Translation.SourceLanguages);
        var targetLanguages = await GetConfiguredLanguages(SettingKeys.Translation.TargetLanguages);
        var subtitleOutputMode = SubtitleOutputModeHelper.Parse(
            await _settingService.GetSetting(SettingKeys.Translation.SubtitleOutputMode));
        var ignoreCaptions = string.Equals(
            await _settingService.GetSetting(SettingKeys.Translation.IgnoreCaptions),
            "true",
            StringComparison.OrdinalIgnoreCase);
        var skipWhenTargetEmbedded = string.Equals(
            await _settingService.GetSetting(SettingKeys.SubtitleValidation.SkipWhenTargetEmbedded) ?? "true",
            "true",
            StringComparison.OrdinalIgnoreCase);
        var ocrEnabled = string.Equals(
            await _settingService.GetSetting(SettingKeys.SubtitleExtraction.OcrEnabled) ?? "true",
            "true",
            StringComparison.OrdinalIgnoreCase);

        // 3. Check auto mode first (when ON, configured source languages are ignored)
        var isAutoMode = string.Equals(
            await _settingService.GetSetting(SettingKeys.Translation.SourceLanguageMode),
            "auto",
            StringComparison.OrdinalIgnoreCase);

        if ((!isAutoMode && sourceLanguages.Count == 0) || targetLanguages.Count == 0)
        {
            return TranslationState.NotApplicable;
        }

        // 4. Check for active translation request
        if (await HasActiveTranslationRequestAsync(media.Id, mediaType))
        {
            // Touch OCR cache files referenced by paused requests so they survive until resume
            await TouchOcrFilesForPausedRequestsAsync(media.Id, mediaType);
            return TranslationState.InProgress;
        }

        // 5. Get external subtitles
        var externalSubtitles = new List<Subtitles>();
        var knownForcedDialogueGeneratedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrEmpty(media.Path))
        {
            try
            {
                var allSubs = await _subtitleService.GetAllSubtitles(media.Path);
                var knownGeneratedPaths = await GetKnownGeneratedSubtitlePathsAsync(media.Id, mediaType);
                knownForcedDialogueGeneratedPaths =
                    await GetKnownForcedDialogueGeneratedSubtitlePathsAsync(media.Id, mediaType);
                externalSubtitles = MediaSubtitleMatcher.FilterMatchingSubtitles(
                    media.FileName,
                    allSubs,
                    knownGeneratedPaths);
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Failed to get external subtitles for {Title}", media.Title);
            }
        }

        var targetDialogueFloor = await TargetDialogueFloor.ResolveAsync(
            _mediaDurationProvider,
            media,
            externalSubtitles,
            targetLanguages);

        var readableEmbeddedSubtitles = embeddedSubtitles
            .Where(subtitle => subtitle.IsReadableSource())
            .ToList();
        var sourceRuntimeSeconds = await SourceSelectionRuntime.ResolveAsync(
            _mediaDurationProvider,
            media,
            readableEmbeddedSubtitles);

        // The same steps the processor takes: an external file first, then the embedded tracks. A
        // state based on anything else promises a translation that is never queued.
        var externalSource = await _sourceSubtitleSnapshotService.ResolveExternalSourceWithAutoAsync(
            media,
            externalSubtitles,
            isAutoMode,
            targetLanguages);
        var embeddedSelection = await _subtitleSourceSelectionService.SelectPrimaryAsync(
            readableEmbeddedSubtitles,
            isAutoMode ? [] : sourceLanguages,
            allowCaptionFallback: !ignoreCaptions,
            targetLanguages: isAutoMode ? targetLanguages : null,
            contentDurationSeconds: sourceRuntimeSeconds);

        // Resolve target format requirements before source check
        // so we can short-circuit if targets are already satisfied
        var formatSourceLanguages = isAutoMode ? [] : sourceLanguages;
        var requiredOutputFormats = subtitleOutputMode == SubtitleOutputMode.MatchSource
            ? SubtitleOutputModeHelper.GetRequiredOutputFormats(
                externalSource != null
                    ? ResolveSubtitleFormat(externalSource.Subtitle)
                    : MapEmbeddedSubtitleFormat(embeddedSelection.SelectedSubtitle?.GetReadableSourceFormat()),
                subtitleOutputMode)
            : await ResolveRequiredOutputFormatsAsync(
                externalSubtitles,
                embeddedSubtitles,
                formatSourceLanguages,
                ignoreCaptions,
                subtitleOutputMode,
                sourceRuntimeSeconds);

        var existingTargetFormats = BuildExistingTargetFormats(
            externalSubtitles,
            embeddedSubtitles,
            targetLanguages,
            skipWhenTargetEmbedded,
            targetDialogueFloor,
            knownForcedDialogueGeneratedPaths);
        var embeddedSatisfiedTargetLanguages = skipWhenTargetEmbedded
            ? EmbeddedTargetSubtitleHelper.GetSatisfiedTargetLanguages(embeddedSubtitles, targetLanguages)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var missingTargets = targetLanguages
            .Where(targetLanguage => !EmbeddedTargetSubtitleHelper.IsSatisfiedTargetLanguage(
                embeddedSatisfiedTargetLanguages,
                targetLanguage))
            .Where(targetLanguage =>
                !existingTargetFormats.TryGetValue(targetLanguage, out var formats) ||
                requiredOutputFormats.Any(requiredFormat => !formats.Contains(requiredFormat)))
            .ToList();

        // A forced track nobody has read yet may hold the full dialogue. The processor reads it and
        // stores the answer, so this only counts as a source until then.
        var hasSource = externalSource != null ||
                        embeddedSelection.SelectedSubtitle != null ||
                        embeddedSelection.SupplementalCandidates.Any(candidate =>
                            candidate.Subtitle.IsUnverifiedForcedDialogue());
        if (!hasSource)
        {
            if (missingTargets.Count == 0)
            {
                return TranslationState.Complete;
            }

            // Auto mode accepts image-based subtitles in any language.
            IReadOnlyCollection<string> ocrLanguages = isAutoMode ? [] : sourceLanguages;
            if (ocrEnabled && OcrSourceCandidates.HasPending(embeddedSubtitles, ocrLanguages, ignoreCaptions))
            {
                return TranslationState.OcrPending;
            }

            if (ocrEnabled && OcrSourceCandidates.HasBlocked(embeddedSubtitles, ocrLanguages, ignoreCaptions))
            {
                return TranslationState.OcrBlocked;
            }

            return TranslationState.AwaitingSource;
        }

        // 6. Check which targets are satisfied
        // In auto mode, use empty source languages for required format resolution (accept all)
        var sourceSnapshot = await _sourceSubtitleSnapshotService.ResolveCurrentSnapshotWithAutoAsync(
            media,
            mediaType,
            embeddedSubtitles,
            externalSubtitles,
            isAutoMode,
            targetLanguages);

        var effectiveTargetLanguages = targetLanguages;
        if (isAutoMode)
        {
            var resolvedSourceLanguage = sourceSnapshot?.SourceLanguage;
            if (!string.IsNullOrWhiteSpace(resolvedSourceLanguage))
            {
                effectiveTargetLanguages = targetLanguages
                    .Where(targetLanguage =>
                        !SubtitleLanguageHelper.LanguageMatches(resolvedSourceLanguage, targetLanguage))
                    .ToList();
                missingTargets = effectiveTargetLanguages
                    .Where(targetLanguage => !EmbeddedTargetSubtitleHelper.IsSatisfiedTargetLanguage(
                        embeddedSatisfiedTargetLanguages,
                        targetLanguage))
                    .Where(targetLanguage =>
                        !existingTargetFormats.TryGetValue(targetLanguage, out var formats) ||
                        requiredOutputFormats.Any(requiredFormat => !formats.Contains(requiredFormat)))
                    .ToList();
            }
        }

        // With the same settings, finished media only misses something because another source is
        // preferred now: one in another format, or one whose language was the source before. Its
        // translation is still good. The check below catches a source that really changed.
        if (isFinishedWithTheseSettings)
        {
            missingTargets.RemoveAll(targetLanguage =>
                (subtitleOutputMode == SubtitleOutputMode.MatchSource &&
                 existingTargetFormats.TryGetValue(targetLanguage, out var formats) &&
                 formats.Count > 0) ||
                (isAutoMode && targetLanguages.Count > 1 && readableEmbeddedSubtitles.Any(subtitle =>
                    SubtitleLanguageHelper.LanguageMatchesEffective(subtitle, targetLanguage))));
        }

        if (missingTargets.Count == 0)
        {
            var staleCheckTargetLanguages = effectiveTargetLanguages
                .Where(targetLanguage => !EmbeddedTargetSubtitleHelper.IsSatisfiedTargetLanguage(
                    embeddedSatisfiedTargetLanguages,
                    targetLanguage))
                .ToList();
            var staleTargets = await _sourceSubtitleSnapshotService.GetStaleTargetLanguagesAsync(
                media.Id,
                mediaType,
                staleCheckTargetLanguages,
                sourceSnapshot);

            if (staleTargets.Count > 0)
            {
                _logger.LogDebug(
                    "Detected stale translated subtitles for {Type} {Id} ({Title}): {Targets}",
                    mediaType,
                    media.Id,
                    media.Title,
                    string.Join(", ", staleTargets));
                return TranslationState.Stale;
            }

            // Touch OCR cache files so they don't expire and trigger wasteful re-OCR
            foreach (var subtitle in embeddedSubtitles)
            {
                if (subtitle.HasUsableOcr())
                {
                    _embeddedSubtitleCacheService.Touch(subtitle.OcrExtractedPath!);
                }
            }

            return TranslationState.Complete;
        }

        if (await HasFailedTranslationRequestAsync(media.Id, mediaType))
        {
            return TranslationState.Failed;
        }

        // Has source, missing targets, no active or failed request = Pending
        return TranslationState.Pending;
    }

    /// <inheritdoc />
    public async Task MarkAllStaleAsync()
    {
        // Only mark items as stale if they are not already Complete or NotApplicable
        // Complete items will be re-validated on next access
        // This preserves progress for items that still satisfy requirements
        
        var movieCount = await _dbContext.Movies
            .Where(m => m.TranslationState != TranslationState.NotApplicable && 
                        m.TranslationState != TranslationState.Complete)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.TranslationState, TranslationState.Stale));

        var episodeCount = await _dbContext.Episodes
            .Where(e => e.TranslationState != TranslationState.NotApplicable && 
                        e.TranslationState != TranslationState.Complete)
            .ExecuteUpdateAsync(s => s.SetProperty(e => e.TranslationState, TranslationState.Stale));

        _logger.LogInformation(
            "Marked {MovieCount} movies and {EpisodeCount} episodes as stale (Complete items preserved)",
            movieCount, episodeCount);
    }

    /// <inheritdoc />
    public async Task<List<(IMedia Media, MediaType Type)>> GetMediaNeedingTranslationAsync(int limit, bool priorityFirst = true)
    {
        var result = new List<(IMedia Media, MediaType Type)>();
        var halfLimit = Math.Max(limit / 2, 1);
        var currentVersion = await GetSettingsVersionAsync();

        // Query movies needing work
        var moviesQuery = _dbContext.Movies
            .Include(m => m.EmbeddedSubtitles)
            .Where(m => !m.ExcludeFromTranslation)
            .Where(m => m.MissingSince == null)
            .Where(m => m.TranslationState == TranslationState.Pending 
                     || m.TranslationState == TranslationState.Stale
                     || m.TranslationState == TranslationState.OcrPending
                     || m.TranslationState == TranslationState.Unknown
                     || m.StateSettingsVersion < currentVersion
                     || (m.TranslationState == TranslationState.AwaitingSource && m.IndexedAt == null));

        if (priorityFirst)
        {
            moviesQuery = moviesQuery
                .OrderByDescending(m => m.IsPriority)
                .ThenBy(m => m.PriorityDate)
                .ThenBy(m => m.LastSubtitleCheckAt) // Oldest check first
                .ThenBy(m => m.DateAdded);
        }
        else
        {
            moviesQuery = moviesQuery
                .OrderBy(m => m.LastSubtitleCheckAt) // Oldest check first
                .ThenBy(m => m.DateAdded);
        }

        var movies = await moviesQuery.Take(halfLimit).ToListAsync();
        result.AddRange(movies.Select(m => ((IMedia)m, MediaType.Movie)));

        // Query episodes needing work  
        var episodesQuery = _dbContext.Episodes
            .Include(e => e.EmbeddedSubtitles)
            .Include(e => e.Season)
            .ThenInclude(s => s.Show)
            .Where(e => !e.ExcludeFromTranslation)
            .Where(e => !e.Season.ExcludeFromTranslation)
            .Where(e => !e.Season.Show.ExcludeFromTranslation)
            .Where(e => e.MissingSince == null)
            .Where(e => e.TranslationState == TranslationState.Pending 
                     || e.TranslationState == TranslationState.Stale
                     || e.TranslationState == TranslationState.OcrPending
                     || e.TranslationState == TranslationState.Unknown
                     || e.StateSettingsVersion < currentVersion
                     || (e.TranslationState == TranslationState.AwaitingSource && e.IndexedAt == null));

        if (priorityFirst)
        {
            episodesQuery = episodesQuery
                .OrderByDescending(e => e.Season.Show.IsPriority)
                .ThenBy(e => e.Season.Show.PriorityDate)
                .ThenBy(e => e.LastSubtitleCheckAt) // Oldest check first (nulls first usually)
                .ThenBy(e => e.DateAdded);
        }
        else
        {
            episodesQuery = episodesQuery
                .OrderBy(e => e.LastSubtitleCheckAt) // Oldest check first
                .ThenBy(e => e.DateAdded);
        }

        var episodes = await episodesQuery.Take(limit - movies.Count).ToListAsync();
        result.AddRange(episodes.Select(e => ((IMedia)e, MediaType.Episode)));

        return result;
    }

    /// <inheritdoc />
    public async Task<int> GetSettingsVersionAsync()
    {
        var versionStr = await _settingService.GetSetting(SettingKeys.Translation.LanguageSettingsVersion);
        return int.TryParse(versionStr, out var version) ? version : 1;
    }

    /// <inheritdoc />
    public async Task IncrementSettingsVersionAsync()
    {
        var current = await GetSettingsVersionAsync();
        var newVersion = current + 1;
        await _settingService.SetSetting(SettingKeys.Translation.LanguageSettingsVersion, newVersion.ToString());
        _logger.LogInformation("Incremented language settings version to {Version}", newVersion);
    }

    /// <inheritdoc />
    public async Task<bool> HasActiveTranslationRequestAsync(int mediaId, MediaType mediaType)
    {
        return await _dbContext.TranslationRequests.AnyAsync(tr =>
            tr.WorkloadKind == TranslationWorkloadKind.Library &&
            tr.MediaId == mediaId &&
            tr.MediaType == mediaType &&
            (tr.Status == TranslationStatus.Pending ||
             tr.Status == TranslationStatus.InProgress ||
             tr.Status == TranslationStatus.Paused));
    }

    /// <inheritdoc />
    public async Task<bool> HasFailedTranslationRequestAsync(int mediaId, MediaType mediaType)
    {
        return await _dbContext.TranslationRequests.AnyAsync(tr =>
            tr.WorkloadKind == TranslationWorkloadKind.Library &&
            tr.MediaId == mediaId &&
            tr.MediaType == mediaType &&
            tr.Status == TranslationStatus.Failed);
    }

    /// <summary>
    /// Touches managed cache files referenced by paused translation requests so they do
    /// not expire under the age-based cleaner while the request waits to resume. Mirrors
    /// the Complete-state touch below: paused requests do not reach that branch because
    /// the active-request check above short-circuits to InProgress.
    /// </summary>
    private async Task TouchOcrFilesForPausedRequestsAsync(int mediaId, MediaType mediaType)
    {
        var pausedPaths = await _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.WorkloadKind == TranslationWorkloadKind.Library)
            .Where(request => request.MediaId == mediaId && request.MediaType == mediaType)
            .Where(request => request.Status == TranslationStatus.Paused)
            .Where(request => request.SubtitleToTranslate != null)
            .Select(request => request.SubtitleToTranslate!)
            .ToListAsync();

        foreach (var path in pausedPaths)
        {
            if (_embeddedSubtitleCacheService.IsManagedCachePath(path))
            {
                _embeddedSubtitleCacheService.Touch(path);
            }
        }
    }

    private async Task<List<string>> GetConfiguredLanguages(string settingKey)
    {
        try
        {
            var languages = await _settingService.GetSettingAsJson<SourceLanguage>(settingKey);
            return languages
                .Select(l => l.Code.ToLowerInvariant())
                .Where(code => !string.IsNullOrWhiteSpace(code))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <inheritdoc />
    public async Task UpdateLastSubtitleCheckAt(int mediaId, MediaType mediaType)
    {
        var now = DateTime.UtcNow;
        if (mediaType == MediaType.Movie)
        {
            await _dbContext.Movies
                .Where(m => m.Id == mediaId)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.LastSubtitleCheckAt, now));
        }
        else
        {
            await _dbContext.Episodes
                .Where(e => e.Id == mediaId)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.LastSubtitleCheckAt, now));
        }
    }

    private async Task<IReadOnlyList<string>> ResolveRequiredOutputFormatsAsync(
        IReadOnlyCollection<Subtitles> externalSubtitles,
        IReadOnlyCollection<EmbeddedSubtitle> embeddedSubtitles,
        IReadOnlyCollection<string> sourceLanguages,
        bool ignoreCaptions,
        SubtitleOutputMode subtitleOutputMode,
        double? sourceRuntimeSeconds)
    {
        var externalSource = ExternalSubtitleCandidateHelper.SelectPrimarySourceCandidate(
            externalSubtitles,
            sourceLanguages,
            ignoreCaptions);

        if (externalSource != null)
        {
            return SubtitleOutputModeHelper.GetRequiredOutputFormats(
                ResolveSubtitleFormat(externalSource.Subtitle),
                subtitleOutputMode);
        }

        var embeddedSourceCandidates = embeddedSubtitles
            .Where(subtitle => subtitle.IsReadableSource())
            .ToList();

        var sourceLanguageList = sourceLanguages.ToList();
        var embeddedSelection = await _subtitleSourceSelectionService.SelectPrimaryAsync(
            embeddedSourceCandidates,
            sourceLanguageList,
            allowCaptionFallback: !ignoreCaptions,
            contentDurationSeconds: sourceRuntimeSeconds);
        if (embeddedSelection.SelectedSubtitle != null)
        {
            return SubtitleOutputModeHelper.GetRequiredOutputFormats(
                MapEmbeddedSubtitleFormat(embeddedSelection.SelectedSubtitle.GetReadableSourceFormat()),
                subtitleOutputMode);
        }

        return SubtitleOutputModeHelper.GetRequiredOutputFormats(".srt", subtitleOutputMode);
    }

    private static string MapEmbeddedSubtitleFormat(string? codecName)
    {
        return SubtitleOutputModeHelper.NormalizeFormat(codecName) switch
        {
            ".ass" => ".ass",
            ".ssa" => ".ssa",
            ".vtt" or ".webvtt" => ".vtt",
            _ => ".srt"
        };
    }

    private static string ResolveSubtitleFormat(Subtitles subtitle)
    {
        if (!string.IsNullOrWhiteSpace(subtitle.Format))
        {
            return subtitle.Format;
        }

        var pathFormat = Path.GetExtension(subtitle.Path);
        if (!string.IsNullOrWhiteSpace(pathFormat))
        {
            return pathFormat;
        }

        return Path.GetExtension(subtitle.FileName);
    }

    private static IReadOnlyDictionary<string, HashSet<string>> BuildExistingTargetFormats(
        IReadOnlyCollection<Subtitles> externalSubtitles,
        IReadOnlyCollection<EmbeddedSubtitle> embeddedSubtitles,
        IReadOnlyCollection<string> targetLanguages,
        bool includeEmbeddedTargets,
        int minimumTargetDialogueEntries,
        IReadOnlySet<string>? knownGeneratedPrimaryTargetPaths = null)
    {
        var existingTargetFormats = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var externalSubtitle in externalSubtitles)
        {
            if (ShouldSkipAsMainTarget(externalSubtitle, minimumTargetDialogueEntries, knownGeneratedPrimaryTargetPaths))
            {
                continue;
            }

            var normalizedLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(externalSubtitle.Language);
            if (string.IsNullOrWhiteSpace(normalizedLanguage))
            {
                continue;
            }

            var normalizedFormat = SubtitleOutputModeHelper.NormalizeFormat(
                ResolveSubtitleFormat(externalSubtitle));
            if (string.IsNullOrWhiteSpace(normalizedFormat))
            {
                continue;
            }

            if (!existingTargetFormats.TryGetValue(normalizedLanguage, out var formats))
            {
                formats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                existingTargetFormats[normalizedLanguage] = formats;
            }

            formats.Add(normalizedFormat);
        }

        if (!includeEmbeddedTargets)
        {
            return existingTargetFormats;
        }

        foreach (var embedded in embeddedSubtitles)
        {
            if (!embedded.IsTextBased || SubtitleLanguageHelper.GetEffectiveLanguage(embedded) == null)
            {
                continue;
            }

            foreach (var targetLanguage in targetLanguages)
            {
                if (!SubtitleLanguageHelper.LanguageMatchesEffective(embedded, targetLanguage))
                {
                    continue;
                }

                var isLingarrGeneratedTarget = IsLingarrGeneratedEmbeddedTarget(embedded);
                if (!isLingarrGeneratedTarget &&
                    SubtitleLanguageHelper.ScoreSubtitleCandidate(embedded, targetLanguage) < 30)
                {
                    break;
                }

                var normalizedLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(targetLanguage);
                if (string.IsNullOrWhiteSpace(normalizedLanguage))
                {
                    break;
                }

                if (!existingTargetFormats.TryGetValue(normalizedLanguage, out var formats))
                {
                    formats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    existingTargetFormats[normalizedLanguage] = formats;
                }

                formats.Add(MapEmbeddedSubtitleFormat(embedded.CodecName));
                break;
            }
        }

        return existingTargetFormats;
    }

    private static bool IsLingarrGeneratedEmbeddedTarget(EmbeddedSubtitle embedded)
    {
        return embedded.Title?.Contains("(Lingarr)", StringComparison.OrdinalIgnoreCase) == true;
    }

    private static bool ShouldSkipAsMainTarget(
        Subtitles subtitle,
        int minimumTargetDialogueEntries,
        IReadOnlySet<string>? knownGeneratedPrimaryTargetPaths)
    {
        return ExternalSubtitleCandidateHelper.ShouldSkipAsMainTarget(subtitle, minimumTargetDialogueEntries) &&
               !IsKnownGeneratedPrimaryTarget(subtitle, knownGeneratedPrimaryTargetPaths);
    }

    private static bool IsKnownGeneratedPrimaryTarget(
        Subtitles subtitle,
        IReadOnlySet<string>? knownGeneratedPrimaryTargetPaths)
    {
        return !string.IsNullOrWhiteSpace(subtitle.Path) &&
               knownGeneratedPrimaryTargetPaths?.Contains(
                   MediaSubtitleMatcher.NormalizePath(subtitle.Path)) == true;
    }

    private async Task<HashSet<string>> GetKnownGeneratedSubtitlePathsAsync(
        int mediaId,
        MediaType mediaType)
    {
        var requests = await _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.WorkloadKind == TranslationWorkloadKind.Library)
            .Where(request => request.MediaId == mediaId && request.MediaType == mediaType)
            .Where(request => request.Status == TranslationStatus.Completed)
            .Where(request => request.GeneratedSubtitlePaths != null && request.GeneratedSubtitlePaths != string.Empty)
            .ToListAsync();

        return MediaSubtitleMatcher.ExtractGeneratedPaths(requests);
    }

    private async Task<HashSet<string>> GetKnownForcedDialogueGeneratedSubtitlePathsAsync(
        int mediaId,
        MediaType mediaType)
    {
        var requests = await _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.WorkloadKind == TranslationWorkloadKind.Library)
            .Where(request => request.MediaId == mediaId && request.MediaType == mediaType)
            .Where(request => request.Status == TranslationStatus.Completed)
            .Where(request => request.SourceSubtitleType == SubtitleLanguageHelper.TypeForcedDialogue)
            .Where(request =>
                (request.GeneratedSubtitlePaths != null && request.GeneratedSubtitlePaths != string.Empty) ||
                (request.TranslatedSubtitle != null && request.TranslatedSubtitle != string.Empty))
            .ToListAsync();

        var paths = MediaSubtitleMatcher.ExtractGeneratedPaths(requests)
            .Select(MediaSubtitleMatcher.NormalizePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var request in requests)
        {
            if (!string.IsNullOrWhiteSpace(request.TranslatedSubtitle))
            {
                paths.Add(MediaSubtitleMatcher.NormalizePath(request.TranslatedSubtitle));
            }
        }

        return paths;
    }
}
