using System.Security.Cryptography;
using System.Text;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Core.Interfaces;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Models.Subtitle;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Lingarr.Server.Services.Subtitle;

public class SourceSubtitleSnapshotService : ISourceSubtitleSnapshotService
{
    private readonly LingarrDbContext _dbContext;
    private readonly ISettingService _settingService;
    private readonly ISubtitleService _subtitleService;
    private readonly ISubtitleSourceSelectionService _subtitleSourceSelectionService;
    private readonly IMediaDurationProvider? _mediaDurationProvider;
    /// <summary>A file with more than one garbled line in this many is not used without a label.</summary>
    private const int MaximumGarbledShare = 20;

    /// <summary>
    /// A file whose last line comes before this share of the runtime is cut off, or timed for
    /// another edit. Credits and previews take less.
    /// </summary>
    private const double EarlyEndingShare = 0.8;

    private readonly ILogger<SourceSubtitleSnapshotService> _logger;

    public SourceSubtitleSnapshotService(
        LingarrDbContext dbContext,
        ISettingService settingService,
        ISubtitleService subtitleService,
        ILogger<SourceSubtitleSnapshotService> logger,
        ISubtitleSourceSelectionService? subtitleSourceSelectionService = null,
        IMediaDurationProvider? mediaDurationProvider = null)
    {
        _mediaDurationProvider = mediaDurationProvider;
        _dbContext = dbContext;
        _settingService = settingService;
        _subtitleService = subtitleService;
        _subtitleSourceSelectionService = subtitleSourceSelectionService ??
            new SubtitleSourceSelectionService(
                subtitleService,
                NullLogger<SubtitleSourceSelectionService>.Instance);
        _logger = logger;
    }

    public async Task<SourceSubtitleSnapshot?> ResolveCurrentSnapshotAsync(
        IMedia media,
        MediaType mediaType,
        IReadOnlyCollection<EmbeddedSubtitle> embeddedSubtitles,
        IReadOnlyCollection<Subtitles>? externalSubtitles = null,
        CancellationToken cancellationToken = default)
    {
        var externalSource = await ResolveExternalSourceAsync(
            media,
            externalSubtitles,
            cancellationToken);

        if (externalSource != null)
        {
            return externalSource.Snapshot;
        }

        var configuredSourceLanguages = await GetConfiguredSourceLanguagesAsync(cancellationToken);
        if (configuredSourceLanguages.Count == 0)
        {
            return null;
        }

        var readableEmbedded = embeddedSubtitles
            .Where(s => s.IsReadableSource())
            .ToList();

        if (readableEmbedded.Count == 0)
        {
            return null;
        }

        var allowCaptionFallback = !await ShouldIgnoreCaptionsAsync(cancellationToken);
        var selection = await _subtitleSourceSelectionService.SelectPrimaryAsync(
            readableEmbedded,
            configuredSourceLanguages,
            allowCaptionFallback,
            cancellationToken: cancellationToken,
            contentDurationSeconds: await SourceSelectionRuntime.ResolveAsync(
                _mediaDurationProvider, media, readableEmbedded, cancellationToken));
        if (selection.SelectedSubtitle == null || string.IsNullOrWhiteSpace(selection.MatchedLanguage))
        {
            return null;
        }

        return CreateEmbeddedSnapshot(selection.SelectedSubtitle, selection.MatchedLanguage);
    }

    public async Task<SourceSubtitleSnapshot?> ResolveCurrentSnapshotWithAutoAsync(
        IMedia media,
        MediaType mediaType,
        IReadOnlyCollection<EmbeddedSubtitle> embeddedSubtitles,
        IReadOnlyCollection<Subtitles>? externalSubtitles,
        bool useAutoMode,
        IReadOnlyList<string>? targetLanguages,
        CancellationToken cancellationToken = default)
    {
        if (!useAutoMode)
        {
            return await ResolveCurrentSnapshotAsync(
                media, mediaType, embeddedSubtitles, externalSubtitles, cancellationToken);
        }

        // In auto mode, bypass configured language filtering — accept all sources
        var externalSource = await ResolveExternalSourceWithAutoAsync(
            media, externalSubtitles, true, targetLanguages, cancellationToken);
        if (externalSource != null)
        {
            return externalSource.Snapshot;
        }

        var readableEmbedded = embeddedSubtitles
            .Where(s => s.IsReadableSource())
            .ToList();

        if (readableEmbedded.Count == 0)
        {
            return null;
        }

        var allowCaptionFallback = !await ShouldIgnoreCaptionsAsync(cancellationToken);
        var selection = await _subtitleSourceSelectionService.SelectPrimaryAsync(
            readableEmbedded,
            [],
            allowCaptionFallback,
            targetLanguages: targetLanguages,
            cancellationToken: cancellationToken,
            contentDurationSeconds: await SourceSelectionRuntime.ResolveAsync(
                _mediaDurationProvider, media, readableEmbedded, cancellationToken));

        if (selection.SelectedSubtitle != null && !string.IsNullOrWhiteSpace(selection.MatchedLanguage))
        {
            return CreateEmbeddedSnapshot(selection.SelectedSubtitle, selection.MatchedLanguage);
        }

        return null;
    }

    public async Task<ResolvedExternalSourceSubtitle?> ResolveExternalSourceAsync(
        IMedia media,
        IReadOnlyCollection<Subtitles>? externalSubtitles = null,
        CancellationToken cancellationToken = default)
    {
        var configuredSourceLanguages = await GetConfiguredSourceLanguagesAsync(cancellationToken);
        if (configuredSourceLanguages.Count == 0)
        {
            return null;
        }

        var ignoreCaptions = await ShouldIgnoreCaptionsAsync(cancellationToken);
        var matchingExternalSubtitles = externalSubtitles?.ToList()
                                       ?? await GetMatchingExternalSubtitlesAsync(media, cancellationToken);

        var externalCandidate = TrySelectExternalSourceCandidate(
            matchingExternalSubtitles,
            configuredSourceLanguages,
            ignoreCaptions);

        if (externalCandidate.Subtitle == null ||
            string.IsNullOrWhiteSpace(externalCandidate.SourceLanguage) ||
            await IsPartialNextToEmbeddedAsync(
                media, externalCandidate.Subtitle, externalCandidate.SourceLanguage, cancellationToken))
        {
            return null;
        }

        return new ResolvedExternalSourceSubtitle
        {
            Subtitle = externalCandidate.Subtitle,
            SourceLanguage = externalCandidate.SourceLanguage,
            Snapshot = CreateExternalSnapshot(externalCandidate.Subtitle.Path, externalCandidate.SourceLanguage)
        };
    }

    public async Task<ResolvedExternalSourceSubtitle?> ResolveExternalSourceWithAutoAsync(
        IMedia media,
        IReadOnlyCollection<Subtitles>? externalSubtitles,
        bool useAutoMode,
        IReadOnlyList<string>? targetLanguages,
        CancellationToken cancellationToken = default)
    {
        if (!useAutoMode)
        {
            return await ResolveExternalSourceAsync(media, externalSubtitles, cancellationToken);
        }

        var ignoreCaptions = await ShouldIgnoreCaptionsAsync(cancellationToken);
        var matchingExternalSubtitles = externalSubtitles?.ToList()
                                       ?? await GetMatchingExternalSubtitlesAsync(media, cancellationToken);
        var knownGeneratedPaths = await GetKnownAutoSourceGeneratedSubtitlePathsAsync(
            media.Id,
            ResolveMediaType(media),
            cancellationToken);
        var sourceCandidates = matchingExternalSubtitles
            .Where(subtitle => string.IsNullOrWhiteSpace(subtitle.Path) ||
                               !knownGeneratedPaths.Contains(MediaSubtitleMatcher.NormalizePath(subtitle.Path)))
            .ToList();

        // Accept all external subtitles regardless of configured languages
        var autoCandidate = await SelectAutoExternalCandidateAsync(
            media, sourceCandidates, ignoreCaptions, targetLanguages);
        if (autoCandidate.Subtitle == null ||
            string.IsNullOrWhiteSpace(autoCandidate.SourceLanguage) ||
            await IsPartialNextToEmbeddedAsync(
                media, autoCandidate.Subtitle, autoCandidate.SourceLanguage, cancellationToken) ||
            await HasEmbeddedInBetterLanguageAsync(
                media,
                autoCandidate.SourceLanguage,
                autoCandidate.IsLanguageInferred,
                ignoreCaptions,
                targetLanguages,
                cancellationToken))
        {
            return null;
        }

        var snapshot = CreateExternalSnapshot(autoCandidate.Subtitle.Path, autoCandidate.SourceLanguage);
        snapshot.IsLanguageInferred = autoCandidate.IsLanguageInferred;
        return new ResolvedExternalSourceSubtitle
        {
            Subtitle = autoCandidate.Subtitle,
            SourceLanguage = autoCandidate.SourceLanguage,
            Snapshot = snapshot
        };
    }

    /// <summary>
    /// Whether a subtitle file has too few lines for the runtime, or ends long before it, while the
    /// media file holds an ordinary track in the same language. External files normally win, but one
    /// that covers only part of the dialogue must not hide the complete track.
    /// </summary>
    private async Task<bool> IsPartialNextToEmbeddedAsync(
        IMedia media,
        Subtitles external,
        string sourceLanguage,
        CancellationToken cancellationToken)
    {
        if (_mediaDurationProvider == null || !File.Exists(external.Path))
        {
            return false;
        }

        var entryCount = SubtitleExtractionService.CountSubtitleEntries(external.Path);
        if (entryCount < 0)
        {
            return false;
        }

        var sameLanguage = (await GetReadableEmbeddedAsync(media, cancellationToken))
            .Where(track => SubtitleLanguageHelper.LanguageMatchesEffective(track, sourceLanguage))
            .ToList();
        if (sameLanguage.Count == 0)
        {
            return false;
        }

        var mediaFilePath = SourceSubtitleResolver.ResolveMediaFilePath(media.Path, media.FileName);
        if (mediaFilePath == null)
        {
            return false;
        }

        var durationSeconds = await _mediaDurationProvider.GetDurationSecondsAsync(mediaFilePath, cancellationToken);
        if (!durationSeconds.HasValue ||
            (entryCount >= SubtitleExtractionService.GetMinimumDialogueEntries(durationSeconds) &&
             !EndsEarly(external.Path, durationSeconds.Value)))
        {
            return false;
        }

        var selection = await _subtitleSourceSelectionService.SelectPrimaryAsync(
            sameLanguage,
            [sourceLanguage],
            allowCaptionFallback: !await ShouldIgnoreCaptionsAsync(cancellationToken),
            cancellationToken: cancellationToken,
            contentDurationSeconds: durationSeconds);

        // Full dialogue is sometimes flagged as forced. It counts until the processor has read it.
        return selection.SelectedSubtitle != null ||
               selection.SupplementalCandidates.Any(candidate => candidate.Subtitle.IsUnverifiedForcedDialogue());
    }

    private static bool EndsEarly(string subtitlePath, double durationSeconds) =>
        SubtitleExtractionService.GetLastEntryEndSeconds(subtitlePath) is { } lastEntryEnd &&
        lastEntryEnd < durationSeconds * EarlyEndingShare;

    /// <summary>
    /// Selects the best external subtitle candidate without filtering by configured source languages.
    /// Used in auto mode when any available external subtitle language is acceptable.
    /// </summary>
    private async Task<(Subtitles? Subtitle, string? SourceLanguage, bool IsLanguageInferred)> SelectAutoExternalCandidateAsync(
        IMedia media,
        List<Subtitles> subtitles,
        bool ignoreCaptions,
        IReadOnlyList<string>? targetLanguages)
    {
        var candidates = new List<(Subtitles Subtitle, string Language, bool IsInferred)>();
        foreach (var subtitle in subtitles
                     .Where(s => !ExternalSubtitleCandidateHelper.ShouldSkipAsPrimarySource(s))
                     .Where(s => !ExternalSubtitleCandidateHelper.IsSupplementalOrCommentary(s)))
        {
            var (language, isInferred) = await ResolveExternalLanguageAsync(media, subtitle);
            if (string.IsNullOrWhiteSpace(language) ||
                language.Equals("und", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (targetLanguages is { Count: > 0 } &&
                !targetLanguages.Any(targetLanguage =>
                    !SubtitleLanguageHelper.LanguageMatches(language, targetLanguage)))
            {
                continue;
            }

            candidates.Add((subtitle, language, isInferred));
        }

        // The order within each quality tier ignores the language, so the better language goes first.
        // Tiers are kept: drawing-heavy files and captions stay behind clean dialogue.
        var selected = ExternalSubtitleCandidateHelper
            .OrderPrimarySourceCandidates(candidates.Select(candidate => candidate.Subtitle), ignoreCaptions)
            .Select(subtitle => candidates.First(candidate => ReferenceEquals(candidate.Subtitle, subtitle)))
            .OrderBy(candidate => GetQualityTier(candidate.Subtitle))
            .ThenByDescending(candidate => targetLanguages is { Count: > 0 }
                ? _subtitleSourceSelectionService.RankLanguage(candidate.Language, targetLanguages)
                : 0)
            .FirstOrDefault();

        return selected;
    }

    private static int GetQualityTier(Subtitles subtitle)
    {
        if (ExternalSubtitleCandidateHelper.IsPathologicalAssSource(subtitle))
        {
            return 1;
        }

        var type = ExternalSubtitleCandidateHelper.GetSubtitleType(subtitle);
        return SubtitleLanguageHelper.IsCaptionSubtitleType(type) ? 2 : 0;
    }

    /// <summary>
    /// Whether the media file holds complete dialogue in a language that translates clearly better
    /// than the external file's. External files win otherwise. A file without a language in its name
    /// also loses to captions and other fallback tracks.
    /// </summary>
    private async Task<bool> HasEmbeddedInBetterLanguageAsync(
        IMedia media,
        string externalLanguage,
        bool isLanguageInferred,
        bool ignoreCaptions,
        IReadOnlyList<string>? targetLanguages,
        CancellationToken cancellationToken)
    {
        if (targetLanguages is not { Count: > 0 })
        {
            return false;
        }

        var requiredScore = _subtitleSourceSelectionService.RankLanguage(externalLanguage, targetLanguages) +
                            SubtitleSourceSelectionService.ClearlyBetterLanguageLead;
        var betterLanguage = (await GetReadableEmbeddedAsync(media, cancellationToken))
            .Where(track => SubtitleLanguageHelper.GetEffectiveLanguage(track) is { } language &&
                            _subtitleSourceSelectionService.RankLanguage(language, targetLanguages) >= requiredScore)
            .ToList();
        if (betterLanguage.Count == 0)
        {
            return false;
        }

        var selection = await _subtitleSourceSelectionService.SelectPrimaryAsync(
            betterLanguage,
            [],
            allowCaptionFallback: !ignoreCaptions,
            targetLanguages: targetLanguages,
            cancellationToken: cancellationToken,
            contentDurationSeconds: await SourceSelectionRuntime.ResolveAsync(
                _mediaDurationProvider, media, betterLanguage, cancellationToken));
        return isLanguageInferred
            ? selection.SelectedSubtitle != null
            : selection.SelectedRole == SubtitleSourceCandidateRole.PrimaryFullDialogue;
    }

    private async Task<List<EmbeddedSubtitle>> GetReadableEmbeddedAsync(
        IMedia media,
        CancellationToken cancellationToken)
    {
        // Folder items have their own ids, which would match the tracks of an unrelated episode.
        if (media is not (Movie or Episode))
        {
            return [];
        }

        var isMovie = media is Movie;
        var embedded = await _dbContext.EmbeddedSubtitles
            .AsNoTracking()
            .Where(track => isMovie ? track.MovieId == media.Id : track.EpisodeId == media.Id)
            .ToListAsync(cancellationToken);
        return embedded.Where(track => track.IsReadableSource()).ToList();
    }

    /// <summary>
    /// The language of the file. Only what its name adds to the name of the media file counts as a
    /// label: a word of the title can look like one ("Where Is Home" would be Icelandic). Without a
    /// label the text decides.
    /// </summary>
    private async Task<(string? Language, bool IsInferred)> ResolveExternalLanguageAsync(IMedia media, Subtitles subtitle)
    {
        var listed = SubtitleLanguageHelper.TryNormalizeKnownLanguageCode(subtitle.Language, out var known)
            ? known
            : null;
        var name = Path.GetFileName(subtitle.Path);
        var mediaName = new[] { media.FileName, Path.GetFileNameWithoutExtension(media.FileName) }
            .FirstOrDefault(candidate => !string.IsNullOrEmpty(candidate) &&
                                         name.StartsWith(candidate, StringComparison.OrdinalIgnoreCase));
        var label = mediaName == null
            ? null
            : SubtitleLanguageHelper.DetectLanguageFromFileName($"media{name[mediaName.Length..]}");
        if (mediaName != null && label == null)
        {
            return (await IdentifyLanguageFromTextAsync(subtitle) ?? listed, true);
        }

        return (listed ??
                label ??
                SubtitleLanguageHelper.DetectLanguageFromFileName(name) ??
                SubtitleLanguageHelper.DetectLanguageFromFileName(subtitle.FileName), false);
    }

    private async Task<string?> IdentifyLanguageFromTextAsync(Subtitles subtitle)
    {
        try
        {
            var items = await _subtitleService.ReadSubtitles(subtitle.Path);
            var lines = items.Select(item => string.Join(' ', item.PlaintextLines)).ToList();

            // A file saved in an old encoding reads as "s\uFFFD v\uFFFD omoare" and translates badly.
            return lines.Count(line => line.Contains('\uFFFD')) * MaximumGarbledShare > lines.Count
                ? null
                : SubtitleScriptAnalyzer.Identify(lines);
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Could not read {Path} to identify its language", subtitle.Path);
            return null;
        }
    }

    public SourceSubtitleSnapshot CreateExternalSnapshot(string subtitlePath, string sourceLanguage)
    {
        var normalizedLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(sourceLanguage);
        var normalizedPath = NormalizePath(subtitlePath);

        long? fileSize = null;
        DateTime? lastWriteUtc = null;
        string? contentHash = null;
        try
        {
            var info = new FileInfo(subtitlePath);
            if (info.Exists)
            {
                fileSize = info.Length;
                lastWriteUtc = info.LastWriteTimeUtc;
                using var stream = info.OpenRead();
                contentHash = Convert.ToHexString(SHA256.HashData(stream));
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to read file metadata for source subtitle snapshot: {Path}", subtitlePath);
        }

        var identity = $"external|{normalizedLanguage}|{normalizedPath}";
        var fingerprint = !string.IsNullOrWhiteSpace(contentHash)
            ? ComputeStringFingerprint($"{identity}|content:{contentHash}|v{SourceSubtitleSnapshot.CurrentVersion}")
            : ComputeMetadataFingerprint(identity, fileSize, lastWriteUtc?.Ticks);

        return new SourceSubtitleSnapshot
        {
            Version = SourceSubtitleSnapshot.CurrentVersion,
            SourceType = SourceSubtitleSnapshot.ExternalType,
            SourceLanguage = normalizedLanguage,
            Identity = identity,
            Fingerprint = fingerprint,
            SourcePath = normalizedPath,
            FileSizeBytes = fileSize,
            LastWriteUtc = lastWriteUtc
        };
    }

    public SourceSubtitleSnapshot CreateEmbeddedSnapshot(EmbeddedSubtitle subtitle, string sourceLanguage)
    {
        var normalizedLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(sourceLanguage);
        var normalizedTitle = (subtitle.Title ?? string.Empty).Trim().ToLowerInvariant();
        var normalizedCodec = (subtitle.CodecName ?? string.Empty).Trim().ToLowerInvariant();
        var ocrMarker = subtitle.HasUsableOcr()
            ? $"|ocr:{subtitle.OcrStatus}|ocrquality:{subtitle.OcrQualityScore}|ocrcues:{subtitle.OcrCueCount}"
            : string.Empty;
        var identity =
            $"embedded|{normalizedLanguage}|stream:{subtitle.StreamIndex}|codec:{normalizedCodec}|title:{normalizedTitle}|forced:{subtitle.IsForced}|default:{subtitle.IsDefault}{ocrMarker}";
        var fingerprint = subtitle.HasUsableOcr()
            ? ComputeOcrFingerprint(identity, subtitle.OcrExtractedPath)
            : ComputeMetadataFingerprint(identity, subtitle.StreamIndex, 0);

        return new SourceSubtitleSnapshot
        {
            Version = SourceSubtitleSnapshot.CurrentVersion,
            SourceType = SourceSubtitleSnapshot.EmbeddedType,
            SourceLanguage = normalizedLanguage,
            Identity = identity,
            Fingerprint = fingerprint,
            StreamIndex = subtitle.StreamIndex
        };
    }

    /// <inheritdoc />
    public async Task<bool> TrySwitchToCurrentSourceAsync(
        TranslationRequest request,
        CancellationToken cancellationToken = default)
    {
        IMedia? media = request.MediaType == MediaType.Movie
            ? await _dbContext.Movies.FirstOrDefaultAsync(movie => movie.Id == request.MediaId, cancellationToken)
            : await _dbContext.Episodes.FirstOrDefaultAsync(episode => episode.Id == request.MediaId, cancellationToken);
        if (media == null)
        {
            return false;
        }

        var useAutoMode = string.Equals(
            await _settingService.GetSetting(SettingKeys.Translation.SourceLanguageMode),
            "auto",
            StringComparison.OrdinalIgnoreCase);
        IReadOnlyList<string> targetLanguages = [request.TargetLanguage];
        var external = await ResolveExternalSourceWithAutoAsync(
            media, null, useAutoMode, targetLanguages, cancellationToken);
        var embedded = external == null
            ? await GetReadableEmbeddedAsync(media, cancellationToken)
            : [];
        var snapshot = external?.Snapshot ?? await ResolveCurrentSnapshotWithAutoAsync(
            media, request.MediaType, embedded, [], useAutoMode, targetLanguages, cancellationToken);
        if (snapshot == null ||
            string.IsNullOrWhiteSpace(snapshot.SourceLanguage) ||
            SubtitleLanguageHelper.LanguageMatches(snapshot.SourceLanguage, request.TargetLanguage) ||
            string.Equals(snapshot.Identity, request.SourceSnapshotIdentity, StringComparison.Ordinal))
        {
            return false;
        }

        _logger.LogInformation(
            "Request {RequestId} switches from source {OldSource} to {NewSource}",
            request.Id,
            request.SourceSnapshotIdentity,
            snapshot.Identity);
        request.SourceLanguage = snapshot.SourceLanguage;
        request.SubtitleToTranslate = external?.Subtitle.Path;
        request.SourceSnapshotVersion = snapshot.Version;
        request.SourceSnapshotType = snapshot.SourceType;
        request.SourceSnapshotIdentity = snapshot.Identity;
        request.SourceSnapshotFingerprint = snapshot.Fingerprint;
        request.SourceSnapshotFileSizeBytes = snapshot.FileSizeBytes;
        request.SourceSnapshotLastWriteUtc = snapshot.LastWriteUtc;
        request.SourceSnapshotStreamIndex = snapshot.StreamIndex;
        return true;
    }

    public bool IsRequestStaleForSnapshot(TranslationRequest request, SourceSubtitleSnapshot currentSnapshot)
    {
        if (!string.IsNullOrWhiteSpace(request.SourceSnapshotFingerprint))
        {
            if (request.SourceSnapshotVersion != currentSnapshot.Version)
            {
                return true;
            }

            return !string.Equals(
                request.SourceSnapshotFingerprint,
                currentSnapshot.Fingerprint,
                StringComparison.Ordinal);
        }

        if (!string.IsNullOrWhiteSpace(request.SourceSnapshotIdentity))
        {
            return !string.Equals(
                request.SourceSnapshotIdentity,
                currentSnapshot.Identity,
                StringComparison.Ordinal);
        }

        // Backward compatibility for requests created before snapshot fields existed.
        if (currentSnapshot.SourceType == SourceSubtitleSnapshot.ExternalType)
        {
            if (!string.IsNullOrWhiteSpace(request.SubtitleToTranslate))
            {
                var requestPath = NormalizePath(request.SubtitleToTranslate);
                if (!string.IsNullOrWhiteSpace(currentSnapshot.SourcePath) &&
                    !string.Equals(requestPath, currentSnapshot.SourcePath, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            if (request.CompletedAt.HasValue && currentSnapshot.LastWriteUtc.HasValue)
            {
                // Allow small timestamp jitter between filesystem and db writes.
                if (currentSnapshot.LastWriteUtc.Value > request.CompletedAt.Value.AddSeconds(1))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public async Task<HashSet<string>> GetStaleTargetLanguagesAsync(
        int mediaId,
        MediaType mediaType,
        IEnumerable<string> targetLanguages,
        SourceSubtitleSnapshot? currentSnapshot,
        CancellationToken cancellationToken = default)
    {
        var staleTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (currentSnapshot == null)
        {
            return staleTargets;
        }

        var normalizedTargets = targetLanguages
            .Select(SubtitleLanguageHelper.NormalizeLanguageCode)
            .Where(lang => !string.IsNullOrWhiteSpace(lang))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (normalizedTargets.Count == 0)
        {
            return staleTargets;
        }

        var requiredOutputFormats = await ResolveRequiredOutputFormatsAsync(currentSnapshot, cancellationToken);
        if (requiredOutputFormats.Count == 0)
        {
            return staleTargets;
        }

        var requests = await _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(tr => tr.WorkloadKind == TranslationWorkloadKind.Library
                         && tr.MediaId == mediaId
                         && tr.MediaType == mediaType
                         && tr.Status == TranslationStatus.Completed
                         && ((tr.SourceDedupeKey == "primary" &&
                              (tr.SourceSubtitleType == null ||
                               (tr.SourceSubtitleType != SubtitleLanguageHelper.TypeForced &&
                                tr.SourceSubtitleType != SubtitleLanguageHelper.TypeSignsSongs))) ||
                             tr.SourceSubtitleType == SubtitleLanguageHelper.TypeForcedDialogue))
            .OrderByDescending(tr => tr.CompletedAt)
            .ThenByDescending(tr => tr.Id)
            .ToListAsync(cancellationToken);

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

                if (IsRequestStaleForSnapshot(request, currentSnapshot) &&
                    !await IsStillBasedOnCurrentContentAsync(request, currentSnapshot, cancellationToken))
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

    /// <summary>
    /// Whether only the choice between existing sources changed. The source the translation was made
    /// from is unchanged, and the one preferred now already existed then. New selection rules do
    /// that, and translating a finished library again for them would be costly.
    /// </summary>
    private async Task<bool> IsStillBasedOnCurrentContentAsync(
        TranslationRequest request,
        SourceSubtitleSnapshot currentSnapshot,
        CancellationToken cancellationToken)
    {
        if (!request.CompletedAt.HasValue || string.IsNullOrWhiteSpace(request.SourceLanguage))
        {
            return false;
        }

        // A file without a language in its name was not considered before, so its age says nothing.
        if (currentSnapshot.SourceType == SourceSubtitleSnapshot.ExternalType &&
            !currentSnapshot.IsLanguageInferred &&
            !(currentSnapshot.LastWriteUtc <= request.CompletedAt))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(request.SourceSnapshotFingerprint))
        {
            // Requests from before fingerprints only know the path they were made from.
            return !File.Exists(request.SubtitleToTranslate) ||
                   File.GetLastWriteTimeUtc(request.SubtitleToTranslate) <= request.CompletedAt;
        }

        if (request.SourceSnapshotVersion != currentSnapshot.Version)
        {
            return false;
        }

        if (request.SourceSnapshotType == SourceSubtitleSnapshot.ExternalType)
        {
            return File.Exists(request.SubtitleToTranslate) &&
                   CreateExternalSnapshot(request.SubtitleToTranslate, request.SourceLanguage).Fingerprint ==
                   request.SourceSnapshotFingerprint;
        }

        var isMovie = request.MediaType == MediaType.Movie;
        var recordedTrack = await _dbContext.EmbeddedSubtitles
            .AsNoTracking()
            .Where(track => isMovie ? track.MovieId == request.MediaId : track.EpisodeId == request.MediaId)
            .FirstOrDefaultAsync(track => track.StreamIndex == request.SourceSnapshotStreamIndex, cancellationToken);
        return recordedTrack != null &&
               CreateEmbeddedSnapshot(recordedTrack, request.SourceLanguage).Fingerprint ==
               request.SourceSnapshotFingerprint;
    }

    private async Task<List<string>> GetConfiguredSourceLanguagesAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var sourceLanguages =
                await _settingService.GetSettingAsJson<SourceLanguage>(SettingKeys.Translation.SourceLanguages);
            return sourceLanguages
                .Select(l => SubtitleLanguageHelper.NormalizeLanguageCode(l.Code))
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private async Task<bool> ShouldIgnoreCaptionsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var ignoreCaptions = await _settingService.GetSetting(SettingKeys.Translation.IgnoreCaptions);
        return string.Equals(ignoreCaptions, "true", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<List<Subtitles>> GetMatchingExternalSubtitlesAsync(
        IMedia media,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(media.Path) || string.IsNullOrWhiteSpace(media.FileName))
        {
            return [];
        }

        try
        {
            var allSubtitles = await _subtitleService.GetAllSubtitles(media.Path);
            return MediaSubtitleMatcher.FilterMatchingSubtitles(
                media.FileName,
                allSubtitles,
                await GetKnownGeneratedLanguagesAsync(media.Id, ResolveMediaType(media), cancellationToken));
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Failed to enumerate subtitles for media {Title}", media.Title);
            return [];
        }
    }

    private static MediaType ResolveMediaType(IMedia media)
    {
        return media is Movie ? MediaType.Movie : MediaType.Episode;
    }

    private async Task<Dictionary<string, string>> GetKnownGeneratedLanguagesAsync(
        int mediaId,
        MediaType mediaType,
        CancellationToken cancellationToken)
    {
        var requests = await _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.WorkloadKind == TranslationWorkloadKind.Library)
            .Where(request => request.MediaId == mediaId && request.MediaType == mediaType)
            .Where(request => request.Status == TranslationStatus.Completed)
            .Where(request => request.GeneratedSubtitlePaths != null && request.GeneratedSubtitlePaths != string.Empty)
            .ToListAsync(cancellationToken);

        return MediaSubtitleMatcher.ExtractGeneratedLanguages(requests);
    }

    private async Task<HashSet<string>> GetKnownAutoSourceGeneratedSubtitlePathsAsync(
        int mediaId,
        MediaType mediaType,
        CancellationToken cancellationToken)
    {
        var requests = await _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.WorkloadKind == TranslationWorkloadKind.Library)
            .Where(request => request.MediaId == mediaId && request.MediaType == mediaType)
            .Where(request => request.Status == TranslationStatus.Completed)
            .Where(request =>
                (request.GeneratedSubtitlePaths != null && request.GeneratedSubtitlePaths != string.Empty) ||
                (request.TranslatedSubtitle != null && request.TranslatedSubtitle != string.Empty))
            .ToListAsync(cancellationToken);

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

    private static (Subtitles? Subtitle, string? SourceLanguage) TrySelectExternalSourceCandidate(
        List<Subtitles> subtitles,
        List<string> configuredSourceLanguages,
        bool ignoreCaptions)
    {
        var selection = ExternalSubtitleCandidateHelper.SelectPrimarySourceCandidate(
            subtitles,
            configuredSourceLanguages,
            ignoreCaptions);
        return (selection?.Subtitle, selection?.SourceLanguage);
    }

    private static string NormalizePath(string path)
    {
        try
        {
            return Path.GetFullPath(path).Trim().ToLowerInvariant();
        }
        catch
        {
            return path.Trim().ToLowerInvariant();
        }
    }

    private static string ComputeMetadataFingerprint(string identity, long? first, long? second)
    {
        var input = $"{identity}|{first?.ToString() ?? "null"}|{second?.ToString() ?? "null"}|v{SourceSubtitleSnapshot.CurrentVersion}";
        return ComputeStringFingerprint(input);
    }

    private async Task<HashSet<string>> ResolveRequiredOutputFormatsAsync(
        SourceSubtitleSnapshot currentSnapshot,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var subtitleOutputMode = SubtitleOutputModeHelper.Parse(
            await _settingService.GetSetting(SettingKeys.Translation.SubtitleOutputMode));
        var sourceFormat = ResolveSourceFormat(currentSnapshot);
        return SubtitleOutputModeHelper.GetRequiredOutputFormats(sourceFormat, subtitleOutputMode)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private async Task<Dictionary<int, int>> BuildEmbeddedContentScoreAdjustmentsAsync(
        IReadOnlyCollection<EmbeddedSubtitle> subtitles,
        CancellationToken cancellationToken)
    {
        var adjustments = new Dictionary<int, int>();

        foreach (var subtitle in subtitles)
        {
            if (string.IsNullOrWhiteSpace(subtitle.ExtractedPath) || !File.Exists(subtitle.ExtractedPath))
            {
                continue;
            }

            try
            {
                var analysis = await AssSubtitleSourceAnalyzer.AnalyzeExtractedSubtitleAsync(
                    subtitle,
                    _subtitleService,
                    cancellationToken);
                if (analysis == null)
                {
                    continue;
                }

                adjustments[subtitle.StreamIndex] = analysis.ContentScoreAdjustment;
                if (analysis.IsPathological)
                {
                    _logger.LogWarning(
                        "Embedded subtitle stream {StreamIndex} ({Title}) looks pathological: drawingEvents={DrawingEvents}, translatableEvents={TranslatableEvents}, duplicateRatio={DuplicateRatio:F2}, avgProviderChars={AverageChars:F2}",
                        subtitle.StreamIndex,
                        subtitle.Title ?? subtitle.CodecName,
                        analysis.DrawingEvents,
                        analysis.TranslatableEvents,
                        analysis.DuplicateRatio,
                        analysis.AverageProviderCharsPerTranslatableCue);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.LogDebug(
                    ex,
                    "Failed to analyze embedded subtitle stream {StreamIndex} at {ExtractedPath}. Falling back to title-based scoring only.",
                    subtitle.StreamIndex,
                    subtitle.ExtractedPath);
            }
        }

        return adjustments;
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

    private static string ResolveSourceFormat(SourceSubtitleSnapshot currentSnapshot)
    {
        if (currentSnapshot.SourceType == SourceSubtitleSnapshot.ExternalType)
        {
            return SubtitleOutputModeHelper.NormalizeFormat(Path.GetExtension(currentSnapshot.SourcePath));
        }

        var codecMarker = "|codec:";
        if (currentSnapshot.Identity.Contains("|ocr:", StringComparison.OrdinalIgnoreCase))
        {
            return SubtitleOutputModeHelper.NormalizeFormat(".srt");
        }

        var markerIndex = currentSnapshot.Identity.IndexOf(codecMarker, StringComparison.OrdinalIgnoreCase);
        if (markerIndex >= 0)
        {
            var codecStart = markerIndex + codecMarker.Length;
            var codecEnd = currentSnapshot.Identity.IndexOf('|', codecStart);
            var codec = codecEnd >= 0
                ? currentSnapshot.Identity[codecStart..codecEnd]
                : currentSnapshot.Identity[codecStart..];
            return SubtitleOutputModeHelper.NormalizeFormat(codec);
        }

        return SubtitleOutputModeHelper.NormalizeFormat(".srt");
    }

    private static string ComputeStringFingerprint(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes);
    }

    private static string ComputeOcrFingerprint(string identity, string? ocrPath)
    {
        if (string.IsNullOrWhiteSpace(ocrPath) || !File.Exists(ocrPath))
        {
            return ComputeMetadataFingerprint(identity, null, null);
        }

        try
        {
            using var stream = File.OpenRead(ocrPath);
            var contentHash = Convert.ToHexString(SHA256.HashData(stream));
            return ComputeStringFingerprint($"{identity}|content:{contentHash}|v{SourceSubtitleSnapshot.CurrentVersion}");
        }
        catch
        {
            try
            {
                var info = new FileInfo(ocrPath);
                return ComputeMetadataFingerprint(
                    identity,
                    info.Exists ? info.Length : null,
                    info.Exists ? info.LastWriteTimeUtc.Ticks : null);
            }
            catch
            {
                return ComputeMetadataFingerprint(identity, null, null);
            }
        }
    }
}
