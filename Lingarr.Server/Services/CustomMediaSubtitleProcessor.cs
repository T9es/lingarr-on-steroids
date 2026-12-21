using System.Security.Cryptography;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Models.Subtitle;
using Lingarr.Server.Services.Subtitle;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lingarr.Server.Services;

public class CustomMediaSubtitleProcessor : ICustomMediaSubtitleProcessor
{
    private readonly LingarrDbContext _dbContext;
    private readonly ITranslationRequestService _translationRequestService;
    private readonly ISubtitleService _subtitleService;
    private readonly ISubtitleExtractionService _subtitleExtractionService;
    private readonly ISourceSubtitleSnapshotService _sourceSubtitleSnapshotService;
    private readonly ISubtitleSourceSelectionService _subtitleSourceSelectionService;
    private readonly ISettingService _settingService;
    private readonly ILogger<CustomMediaSubtitleProcessor> _logger;

    public CustomMediaSubtitleProcessor(
        LingarrDbContext dbContext,
        ITranslationRequestService translationRequestService,
        ISubtitleService subtitleService,
        ISubtitleExtractionService subtitleExtractionService,
        ISourceSubtitleSnapshotService sourceSubtitleSnapshotService,
        ISettingService settingService,
        ILogger<CustomMediaSubtitleProcessor> logger,
        ISubtitleSourceSelectionService? subtitleSourceSelectionService = null)
    {
        _dbContext = dbContext;
        _translationRequestService = translationRequestService;
        _subtitleService = subtitleService;
        _subtitleExtractionService = subtitleExtractionService;
        _sourceSubtitleSnapshotService = sourceSubtitleSnapshotService;
        _subtitleSourceSelectionService = subtitleSourceSelectionService ??
            new SubtitleSourceSelectionService(
                subtitleService,
                NullLogger<SubtitleSourceSelectionService>.Instance);
        _settingService = settingService;
        _logger = logger;
    }

    public async Task<int> ProcessCustomItemForceAsync(
        CustomMediaItem item,
        bool forceProcess = true,
        bool forceTranslation = true,
        bool forcePriority = false)
    {
        var trackedItem = await _dbContext.CustomMediaItems
            .Include(customMediaItem => customMediaItem.CustomSource)
            .FirstOrDefaultAsync(customMediaItem => customMediaItem.Id == item.Id);

        if (trackedItem == null || string.IsNullOrWhiteSpace(trackedItem.Path))
        {
            return 0;
        }

        var mediaDirectory = PathStringHelper.GetDirectoryName(trackedItem.Path);
        if (string.IsNullOrWhiteSpace(mediaDirectory))
        {
            return 0;
        }

        var sourceLanguages = await GetLanguagesSetting<SourceLanguage>(SettingKeys.Translation.SourceLanguages);
        var targetLanguages = await GetLanguagesSetting<TargetLanguage>(SettingKeys.Translation.TargetLanguages);
        var ignoreCaptions = await _settingService.GetSetting(SettingKeys.Translation.IgnoreCaptions) ?? string.Empty;
        var skipWhenTargetEmbedded = await _settingService.GetSetting(
            SettingKeys.SubtitleValidation.SkipWhenTargetEmbedded) ?? "true";

        if (sourceLanguages.Count == 0 || targetLanguages.Count == 0)
        {
            return 0;
        }

        var externalSubtitles = await LoadMatchingExternalSubtitlesAsync(mediaDirectory, trackedItem.FileName);
        MediaSubtitleMatcher.FillMissingLanguages(
            externalSubtitles,
            await MediaSubtitleMatcher.GetGeneratedLanguagesForFolderItemAsync(_dbContext, trackedItem.Id));
        var embeddedSubtitles = await _subtitleExtractionService.ProbeEmbeddedSubtitles(trackedItem.Path);
        var mediaHash = CreateHash(externalSubtitles, embeddedSubtitles, sourceLanguages, targetLanguages, ignoreCaptions);

        if (!forceProcess && !string.IsNullOrWhiteSpace(trackedItem.MediaHash) && trackedItem.MediaHash == mediaHash)
        {
            return 0;
        }

        var mediaType = trackedItem.ItemKind == CustomMediaItemKind.Movie ? MediaType.Movie : MediaType.Episode;
        var externalSource = await _sourceSubtitleSnapshotService.ResolveExternalSourceAsync(
            trackedItem,
            externalSubtitles);
        externalSource ??= ResolveExternalSourceFallback(
            externalSubtitles,
            sourceLanguages,
            ignoreCaptions.Equals("true", StringComparison.OrdinalIgnoreCase));
        var sourceSubtitle = externalSource?.Subtitle;
        string? selectedSourceLanguage = externalSource?.SourceLanguage;
        string? selectedSourceFormat = sourceSubtitle?.Format;
        bool useEmbeddedFallback = false;

        if (sourceSubtitle == null)
        {
            var embeddedMatch = await _subtitleSourceSelectionService.SelectPrimaryAsync(
                embeddedSubtitles.Where(subtitle => subtitle.IsTextBased).ToList(),
                sourceLanguages,
                allowCaptionFallback: !ignoreCaptions.Equals("true", StringComparison.OrdinalIgnoreCase));

            if (embeddedMatch.SelectedSubtitle == null)
            {
                trackedItem.MediaHash = mediaHash;
                await _dbContext.SaveChangesAsync();
                return 0;
            }

            selectedSourceLanguage = embeddedMatch.MatchedLanguage;
            selectedSourceFormat = embeddedMatch.SelectedSubtitle.CodecName;
            useEmbeddedFallback = true;
        }

        if (string.IsNullOrWhiteSpace(selectedSourceLanguage))
        {
            trackedItem.MediaHash = mediaHash;
            await _dbContext.SaveChangesAsync();
            return 0;
        }

        var subtitleOutputMode = SubtitleOutputModeHelper.Parse(
            await _settingService.GetSetting(SettingKeys.Translation.SubtitleOutputMode));
        var requiredOutputFormats = SubtitleOutputModeHelper.GetRequiredOutputFormats(
            sourceSubtitle != null
                ? ResolveSubtitleFormat(sourceSubtitle)
                : MapEmbeddedSubtitleFormat(selectedSourceFormat),
            subtitleOutputMode);
        var requiredOutputFormatsKey = SubtitleOutputModeHelper.SerializeFormats(requiredOutputFormats);

        var existingOutputLanguages = BuildExistingOutputLanguages(
            externalSubtitles,
            embeddedSubtitles,
            targetLanguages,
            !forceTranslation && skipWhenTargetEmbedded.Equals("true", StringComparison.OrdinalIgnoreCase));
        var embeddedSatisfiedTargetLanguages =
            !forceTranslation && skipWhenTargetEmbedded.Equals("true", StringComparison.OrdinalIgnoreCase)
                ? EmbeddedTargetSubtitleHelper.GetSatisfiedTargetLanguages(embeddedSubtitles, targetLanguages)
                : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var currentSnapshot = await _sourceSubtitleSnapshotService.ResolveCurrentSnapshotAsync(
            trackedItem,
            mediaType,
            embeddedSubtitles,
            externalSubtitles);
        var staleCheckTargetLanguages = targetLanguages
            .Where(targetLanguage => !EmbeddedTargetSubtitleHelper.IsSatisfiedTargetLanguage(
                embeddedSatisfiedTargetLanguages,
                targetLanguage))
            .ToList();
        var staleTargets = forceTranslation
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : await GetStaleTargetLanguagesAsync(
                trackedItem.Id,
                staleCheckTargetLanguages,
                currentSnapshot,
                requiredOutputFormats);
        var translationsQueued = 0;

        foreach (var targetLanguage in targetLanguages)
        {
            var normalizedTargetLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(targetLanguage);
            if (!forceTranslation &&
                EmbeddedTargetSubtitleHelper.IsSatisfiedTargetLanguage(
                    embeddedSatisfiedTargetLanguages,
                    targetLanguage))
            {
                continue;
            }

            if (!forceTranslation &&
                existingOutputLanguages.TryGetValue(targetLanguage, out var existingFormats) &&
                requiredOutputFormats.All(existingFormats.Contains) &&
                !staleTargets.Contains(normalizedTargetLanguage))
            {
                continue;
            }

            var blockingRequest = await FindBlockingRequestAsync(
                trackedItem.Id,
                selectedSourceLanguage,
                targetLanguage,
                requiredOutputFormatsKey);
            if (blockingRequest != null)
            {
                // A manual translate (the only caller that sets priority) retries a failed
                // request; automation leaves failures to the retry job.
                if (forcePriority && blockingRequest.Status == TranslationStatus.Failed)
                {
                    var retry = await _translationRequestService.RetryTranslationRequest(blockingRequest);
                    if (retry?.Retried == true) translationsQueued++;
                }

                continue;
            }

            // This target is missing or outdated, so an earlier finished request has to run again.
            // Without restarting it, the request would be skipped as a duplicate.
            var restartsFinishedRequest = await _dbContext.TranslationRequests.AnyAsync(request =>
                request.CustomMediaItemId == trackedItem.Id &&
                request.TargetLanguage == targetLanguage &&
                request.Status == TranslationStatus.Completed);

            await _translationRequestService.CreateRequest(new TranslateAbleSubtitle
            {
                MediaId = 0,
                MediaType = mediaType,
                WorkloadKind = TranslationWorkloadKind.CustomSource,
                CustomMediaItemId = trackedItem.Id,
                SubtitlePath = useEmbeddedFallback ? null : sourceSubtitle!.Path,
                SubtitleFormat = selectedSourceFormat,
                SourceLanguage = selectedSourceLanguage,
                TargetLanguage = targetLanguage
            }, forcePriority || restartsFinishedRequest);

            translationsQueued++;
        }

        trackedItem.MediaHash = mediaHash;
        await _dbContext.SaveChangesAsync();
        return translationsQueued;
    }

    private async Task<List<Subtitles>> LoadMatchingExternalSubtitlesAsync(string mediaDirectory, string mediaFileName)
    {
        var allSubtitles = await _subtitleService.GetAllSubtitles(mediaDirectory);
        var mediaNameNoExtension = PathStringHelper.GetFileNameWithoutExtension(mediaFileName);

        return allSubtitles
            .Where(subtitle =>
                subtitle.FileName.StartsWith(mediaFileName + ".", StringComparison.OrdinalIgnoreCase) ||
                subtitle.FileName.Equals(mediaFileName, StringComparison.OrdinalIgnoreCase) ||
                subtitle.FileName.StartsWith(mediaNameNoExtension + ".", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static Dictionary<string, HashSet<string>> BuildExistingOutputLanguages(
        IReadOnlyCollection<Subtitles> externalSubtitles,
        IReadOnlyCollection<EmbeddedSubtitle> embeddedSubtitles,
        IReadOnlyCollection<string> targetLanguages,
        bool includeEmbeddedTargets)
    {
        var result = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var subtitle in externalSubtitles)
        {
            if (ExternalSubtitleCandidateHelper.ShouldSkipAsMainTarget(subtitle))
            {
                continue;
            }

            var normalizedLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(subtitle.Language);
            if (string.IsNullOrWhiteSpace(normalizedLanguage))
            {
                continue;
            }

            if (!result.TryGetValue(normalizedLanguage, out var formats))
            {
                formats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                result[normalizedLanguage] = formats;
            }

            formats.Add(ResolveSubtitleFormat(subtitle));
        }

        if (!includeEmbeddedTargets)
        {
            return result;
        }

        foreach (var subtitle in embeddedSubtitles.Where(subtitle => subtitle.IsTextBased && !string.IsNullOrWhiteSpace(subtitle.Language)))
        {
            foreach (var targetLanguage in targetLanguages)
            {
                if (!SubtitleLanguageHelper.LanguageMatches(subtitle.Language, targetLanguage))
                {
                    continue;
                }

                if (SubtitleLanguageHelper.ScoreSubtitleCandidate(subtitle, targetLanguage) < 30)
                {
                    break;
                }

                var normalizedLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(targetLanguage);
                if (string.IsNullOrWhiteSpace(normalizedLanguage))
                {
                    break;
                }

                if (!result.TryGetValue(normalizedLanguage, out var formats))
                {
                    formats = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    result[normalizedLanguage] = formats;
                }

                formats.Add(MapEmbeddedSubtitleFormat(subtitle.CodecName));
                break;
            }
        }

        return result;
    }

    private ResolvedExternalSourceSubtitle? ResolveExternalSourceFallback(
        IReadOnlyCollection<Subtitles> externalSubtitles,
        IReadOnlyList<string> sourceLanguages,
        bool ignoreCaptions)
    {
        foreach (var sourceLanguage in sourceLanguages)
        {
            var matchingSubtitles = externalSubtitles
                .Where(subtitle => IsUsableExternalSourceCandidate(subtitle, sourceLanguage))
                .ToList();
            if (matchingSubtitles.Count == 0)
            {
                continue;
            }

            var selected = matchingSubtitles
                .FirstOrDefault(subtitle => string.IsNullOrWhiteSpace(subtitle.Caption));
            if (selected == null && ignoreCaptions)
            {
                continue;
            }

            selected ??= matchingSubtitles.First();

            var normalizedLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(sourceLanguage);
            var snapshot = _sourceSubtitleSnapshotService.CreateExternalSnapshot(
                selected.Path,
                normalizedLanguage) ?? new SourceSubtitleSnapshot
                {
                    Version = SourceSubtitleSnapshot.CurrentVersion,
                    SourceType = SourceSubtitleSnapshot.ExternalType,
                    SourceLanguage = normalizedLanguage,
                    Identity = $"external|{normalizedLanguage}|{selected.Path}",
                    Fingerprint = string.Empty,
                    SourcePath = selected.Path
                };

            return new ResolvedExternalSourceSubtitle
            {
                Subtitle = selected,
                SourceLanguage = normalizedLanguage,
                Snapshot = snapshot
            };
        }

        return null;
    }

    private static bool IsUsableExternalSourceCandidate(Subtitles candidate, string sourceLanguage)
    {
        if (!SubtitleLanguageHelper.LanguageMatches(candidate.Language, sourceLanguage))
        {
            return false;
        }

        var fileName = PathStringHelper.GetFileName(candidate.Path);
        if (fileName.StartsWith("lingarr_temp_source_", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (ExternalSubtitleCandidateHelper.IsSupplementalOrCommentary(candidate))
        {
            return false;
        }

        if (ExternalSubtitleCandidateHelper.ShouldSkipAsPrimarySource(candidate))
        {
            return false;
        }

        return true;
    }

    private async Task<List<string>> GetLanguagesSetting<T>(string settingName) where T : class, ILanguage
    {
        var languages = await _settingService.GetSettingAsJson<T>(settingName);
        return languages
            .Select(language => language.Code.ToLowerInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// Returns the active or failed request that already covers this translation, if any,
    /// preferring an active one.
    /// </summary>
    private async Task<TranslationRequest?> FindBlockingRequestAsync(
        int customMediaItemId,
        string sourceLanguage,
        string targetLanguage,
        string requestedRequiredOutputFormats)
    {
        var workloadItemKey = $"custom:{customMediaItemId}";
        return await _dbContext.TranslationRequests
            .Where(request =>
                (request.WorkloadItemKey == workloadItemKey ||
                 (request.WorkloadKind == TranslationWorkloadKind.CustomSource &&
                    request.CustomMediaItemId == customMediaItemId)) &&
                request.SourceLanguage == sourceLanguage &&
                request.TargetLanguage == targetLanguage &&
                (request.IsActive == true || request.Status == TranslationStatus.Failed))
            .OrderByDescending(request => request.IsActive == true)
            .FirstOrDefaultAsync();
    }

    private async Task<HashSet<string>> GetStaleTargetLanguagesAsync(
        int customMediaItemId,
        IEnumerable<string> targetLanguages,
        SourceSubtitleSnapshot? currentSnapshot,
        IReadOnlyCollection<string> requiredOutputFormats)
    {
        var staleTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (currentSnapshot == null || requiredOutputFormats.Count == 0)
        {
            return staleTargets;
        }

        var normalizedTargets = targetLanguages
            .Select(SubtitleLanguageHelper.NormalizeLanguageCode)
            .Where(language => !string.IsNullOrWhiteSpace(language))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (normalizedTargets.Count == 0)
        {
            return staleTargets;
        }

        var requests = await _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.WorkloadKind == TranslationWorkloadKind.CustomSource
                              && request.CustomMediaItemId == customMediaItemId
                              && request.Status == TranslationStatus.Completed)
            .OrderByDescending(request => request.CompletedAt)
            .ThenByDescending(request => request.Id)
            .ToListAsync();

        foreach (var normalizedTarget in normalizedTargets)
        {
            var remainingFormats = new HashSet<string>(requiredOutputFormats, StringComparer.OrdinalIgnoreCase);
            foreach (var request in requests)
            {
                var requestTarget = SubtitleLanguageHelper.NormalizeLanguageCode(request.TargetLanguage);
                if (!string.Equals(requestTarget, normalizedTarget, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var coveredFormats = GetRequestCoveredFormats(request);
                coveredFormats.IntersectWith(remainingFormats);
                if (coveredFormats.Count == 0)
                {
                    continue;
                }

                if (_sourceSubtitleSnapshotService.IsRequestStaleForSnapshot(request, currentSnapshot))
                {
                    staleTargets.Add(normalizedTarget);
                    break;
                }

                remainingFormats.ExceptWith(coveredFormats);
                if (remainingFormats.Count == 0)
                {
                    break;
                }
            }
        }

        return staleTargets;
    }

    private static string NormalizeRequiredOutputFormats(
        string? requiredOutputFormats,
        string? sourceSubtitleFormat,
        string? subtitleOutputMode = null)
    {
        if (!string.IsNullOrWhiteSpace(requiredOutputFormats))
        {
            var normalized = SubtitleOutputModeHelper.SerializeFormats(
                SubtitleOutputModeHelper.DeserializeFormats(requiredOutputFormats));
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                return normalized;
            }
        }

        return SubtitleOutputModeHelper.SerializeFormats(
            SubtitleOutputModeHelper.GetRequiredOutputFormats(
                sourceSubtitleFormat,
                SubtitleOutputModeHelper.Parse(subtitleOutputMode)));
    }

    private static string CreateHash(
        IReadOnlyCollection<Subtitles> subtitles,
        IReadOnlyCollection<EmbeddedSubtitle> embeddedSubtitles,
        IReadOnlyCollection<string> sourceLanguages,
        IReadOnlyCollection<string> targetLanguages,
        string ignoreCaptions)
    {
        using var sha256 = SHA256.Create();
        var subtitlePaths = string.Join("|", subtitles.Select(subtitle => subtitle.Path).OrderBy(path => path));
        var embeddedTokens = string.Join("|", embeddedSubtitles
            .OrderBy(subtitle => subtitle.StreamIndex)
            .Select(subtitle =>
                $"{subtitle.StreamIndex}:{subtitle.Language?.ToLowerInvariant()}:{subtitle.CodecName}:{subtitle.IsTextBased}:{subtitle.IsDefault}:{subtitle.IsForced}"));
        var sourceLanguageKey = string.Join(",", sourceLanguages.OrderBy(language => language));
        var targetLanguageKey = string.Join(",", targetLanguages.OrderBy(language => language));
        var hashInput = $"{subtitlePaths}|{embeddedTokens}|{sourceLanguageKey}|{targetLanguageKey}|{ignoreCaptions}|custom-v1";
        var hashBytes = sha256.ComputeHash(System.Text.Encoding.UTF8.GetBytes(hashInput));
        return Convert.ToBase64String(hashBytes);
    }

    private static string ResolveSubtitleFormat(Subtitles subtitle)
    {
        if (!string.IsNullOrWhiteSpace(subtitle.Format))
        {
            return SubtitleOutputModeHelper.NormalizeFormat(subtitle.Format);
        }

        var fromPath = Path.GetExtension(subtitle.Path);
        if (!string.IsNullOrWhiteSpace(fromPath))
        {
            return SubtitleOutputModeHelper.NormalizeFormat(fromPath);
        }

        return SubtitleOutputModeHelper.NormalizeFormat(Path.GetExtension(subtitle.FileName));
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

    private static HashSet<string> GetRequestCoveredFormats(TranslationRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.GeneratedOutputFormats))
        {
            return SubtitleOutputModeHelper.DeserializeFormats(request.GeneratedOutputFormats)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(request.RequiredOutputFormats))
        {
            return SubtitleOutputModeHelper.DeserializeFormats(request.RequiredOutputFormats)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
        }

        if (!string.IsNullOrWhiteSpace(request.TranslatedSubtitle))
        {
            return [SubtitleOutputModeHelper.NormalizeFormat(Path.GetExtension(request.TranslatedSubtitle))];
        }

        var sourceFormat = SubtitleOutputModeHelper.NormalizeFormat(
            request.SourceSubtitleFormat ?? Path.GetExtension(request.SubtitleToTranslate));
        var subtitleOutputMode = SubtitleOutputModeHelper.Parse(request.SubtitleOutputMode);
        return SubtitleOutputModeHelper.GetRequiredOutputFormats(sourceFormat, subtitleOutputMode)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }
}
