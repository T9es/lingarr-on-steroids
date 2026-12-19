using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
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
using Lingarr.Server.Services.Translation;
using Microsoft.EntityFrameworkCore;

namespace Lingarr.Server.Services.Subtitle;

/// <inheritdoc />
public class LibraryCheckService : ILibraryCheckService
{
    private const int RequeueLimit = 50;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly LingarrDbContext _dbContext;
    private readonly ISettingService _settingService;
    private readonly ISubtitleService _subtitleService;
    private readonly ISourceSubtitleSnapshotService _snapshotService;
    private readonly ISubtitleSourceSelectionService _sourceSelectionService;
    private readonly ISubtitleExtractionService _extractionService;
    private readonly ISubtitleQualityValidatorService _qualityValidator;
    private readonly IMediaSubtitleProcessor _mediaSubtitleProcessor;
    private readonly IMediaDurationProvider? _mediaDurationProvider;
    private readonly ILogger<LibraryCheckService> _logger;

    public LibraryCheckService(
        LingarrDbContext dbContext,
        ISettingService settingService,
        ISubtitleService subtitleService,
        ISourceSubtitleSnapshotService snapshotService,
        ISubtitleSourceSelectionService sourceSelectionService,
        ISubtitleExtractionService extractionService,
        ISubtitleQualityValidatorService qualityValidator,
        IMediaSubtitleProcessor mediaSubtitleProcessor,
        ILogger<LibraryCheckService> logger,
        IMediaDurationProvider? mediaDurationProvider = null)
    {
        _mediaDurationProvider = mediaDurationProvider;
        _dbContext = dbContext;
        _settingService = settingService;
        _subtitleService = subtitleService;
        _snapshotService = snapshotService;
        _sourceSelectionService = sourceSelectionService;
        _extractionService = extractionService;
        _qualityValidator = qualityValidator;
        _mediaSubtitleProcessor = mediaSubtitleProcessor;
        _logger = logger;
    }

    private sealed record CheckOptions(
        List<string> SourceLanguages,
        List<string> TargetLanguages,
        bool AutoSource,
        bool IgnoreCaptions,
        bool SkipWhenTargetEmbedded,
        SubtitleOutputMode OutputMode);

    private sealed record MediaToCheck(
        IMedia Media,
        MediaType Type,
        string Title,
        List<EmbeddedSubtitle> Embedded);

    /// <summary>The subtitle a media item is translated from, readable at <see cref="Path"/>.</summary>
    private sealed record Source(
        string Language,
        string Path,
        string Format,
        SourceSubtitleSnapshot Snapshot,
        bool IsTemporary);

    /// <inheritdoc />
    public async Task RunAsync(LibraryCheckProgress progress, CancellationToken cancellationToken)
    {
        var options = await LoadOptionsAsync();
        var media = await LoadCompletedMediaAsync(cancellationToken);
        var result = new LibraryCheckResult();
        progress.Total = media.Count;

        foreach (var item in media)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await CheckMediaAsync(item, options, result, cancellationToken);
                result.Checked++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Library check could not check {Title}", item.Title);
                result.Failed++;
            }

            progress.Processed++;
        }

        result.CompletedAt = DateTime.UtcNow;
        result.Findings = result.Findings
            .DistinctBy(finding => finding.Id)
            .OrderBy(finding => finding.Group)
            .ThenBy(finding => finding.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
        await _settingService.SetSetting(
            SettingKeys.SubtitleValidation.LibraryCheckResult,
            JsonSerializer.Serialize(result, JsonOptions));
    }

    /// <inheritdoc />
    public async Task<LibraryCheckResult?> GetResultAsync(CancellationToken cancellationToken)
    {
        var result = await LoadResultAsync();
        if (result == null)
        {
            return null;
        }

        var ignored = await LoadIgnoredAsync();
        result.IgnoredCount = result.Findings.RemoveAll(finding => ignored.Contains(finding.Id));

        // Requests that are still waiting, and those that finished after the files were read.
        var requests = await _dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.WorkloadKind == TranslationWorkloadKind.Library &&
                              request.MediaId != null &&
                              (request.Status == TranslationStatus.Pending ||
                               request.Status == TranslationStatus.InProgress ||
                               (request.Status == TranslationStatus.Completed &&
                                request.CompletedAt > result.CompletedAt)))
            .Select(request => new { request.MediaType, request.MediaId, request.TargetLanguage, request.Status })
            .ToListAsync(cancellationToken);

        foreach (var finding in result.Findings)
        {
            var own = requests
                .Where(request =>
                    request.MediaType == finding.MediaType &&
                    request.MediaId == finding.MediaId &&
                    (finding.TargetLanguage.Length == 0 ||
                     SubtitleLanguageHelper.LanguageMatches(request.TargetLanguage, finding.TargetLanguage)))
                .ToList();
            finding.IsQueued = own.Any(request => request.Status != TranslationStatus.Completed);
            finding.TranslatedSince = !finding.IsQueued && own.Count > 0;
        }

        return result;
    }

    /// <inheritdoc />
    public async Task IgnoreAsync(IReadOnlyCollection<string> ids)
    {
        var ignored = await LoadIgnoredAsync();
        ignored.UnionWith(ids);
        await SaveIgnoredAsync(ignored);
    }

    /// <inheritdoc />
    public Task RestoreIgnoredAsync() => SaveIgnoredAsync([]);

    /// <inheritdoc />
    public async Task<LibraryCheckRequeueResult> RequeueAsync(
        IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken)
    {
        var result = await GetResultAsync(cancellationToken);
        // A bad source needs another source to be chosen; translating it again changes nothing.
        var wanted = (result?.Findings ?? [])
            .Where(finding => ids.Contains(finding.Id) &&
                              finding.Group != LibraryCheckGroup.BadSource &&
                              !finding.IsQueued &&
                              !finding.TranslatedSince)
            .DistinctBy(finding => (finding.MediaType, finding.MediaId, finding.TargetLanguage))
            .Take(RequeueLimit);

        var queued = 0;
        foreach (var finding in wanted)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IMedia? media = finding.MediaType == MediaType.Movie
                ? await _dbContext.Movies.FindAsync([finding.MediaId], cancellationToken)
                : await _dbContext.Episodes.FindAsync([finding.MediaId], cancellationToken);
            if (media == null)
            {
                continue;
            }

            queued += await _mediaSubtitleProcessor.ProcessMediaForceTargetAsync(
                media,
                finding.MediaType,
                finding.TargetLanguage,
                forceProcess: true,
                forceTranslation: true,
                forcePriority: true,
                queueTranslations: true,
                maxTranslationsToQueue: 1);
        }

        return new LibraryCheckRequeueResult(queued);
    }

    private async Task CheckMediaAsync(
        MediaToCheck item,
        CheckOptions options,
        LibraryCheckResult result,
        CancellationToken cancellationToken)
    {
        var (media, type, _, embedded) = item;
        if (string.IsNullOrEmpty(media.Path) || !Directory.Exists(media.Path))
        {
            throw new DirectoryNotFoundException($"Media folder is not readable: {media.Path}");
        }

        var external = MediaSubtitleMatcher.FilterMatchingSubtitles(
            media.FileName,
            await _subtitleService.GetAllSubtitles(media.Path),
            await MediaSubtitleProcessor.GetKnownGeneratedSubtitlePathsAsync(_dbContext, media.Id, type));
        var forcedDialogueOutputs =
            await MediaSubtitleProcessor.GetKnownForcedDialogueGeneratedSubtitlePathsAsync(
                _dbContext, media.Id, type);
        // Tracks Lingarr muxed in itself always count; other tracks only if the setting says so.
        var inContainer = EmbeddedTargetSubtitleHelper.GetSatisfiedTargetLanguages(
            options.SkipWhenTargetEmbedded
                ? embedded
                : embedded.Where(track => track.Title?.Contains("(Lingarr)") == true).ToList(),
            options.TargetLanguages);

        var targets = options.TargetLanguages
            .Where(target => !EmbeddedTargetSubtitleHelper.IsSatisfiedTargetLanguage(inContainer, target))
            .Select(target => (Language: target, File: TargetFile(external, target, forcedDialogueOutputs)))
            .ToList();
        if (targets.Count == 0)
        {
            return;
        }

        var source = await FindSourceAsync(item, external, options, cancellationToken);
        try
        {
            if (source != null && options.AutoSource)
            {
                targets.RemoveAll(target => SubtitleLanguageHelper.LanguageMatches(source.Language, target.Language));
            }

            foreach (var (language, file) in targets)
            {
                if (file == null)
                {
                    result.Findings.Add(NewFinding(item, LibraryCheckGroup.Missing, "no_file", language, source));
                }
            }

            var present = targets.Where(target => target.File != null).ToList();
            var sourcePath = source?.Path ?? SparseSourcePath(external, options);
            if (sourcePath != null)
            {
                await ReportSparseSourceAsync(item, sourcePath, source, result);
            }

            if (source == null)
            {
                if (sourcePath == null && present.Count > 0)
                {
                    result.NotCompared++;
                }

                return;
            }

            foreach (var (language, file) in present)
            {
                await CheckTargetAsync(item, source, language, file!, external, options, result, cancellationToken);
            }
        }
        finally
        {
            if (source?.IsTemporary == true && File.Exists(source.Path))
            {
                File.Delete(source.Path);
            }
        }
    }

    private async Task CheckTargetAsync(
        MediaToCheck item,
        Source source,
        string language,
        Subtitles file,
        List<Subtitles> external,
        CheckOptions options,
        LibraryCheckResult result,
        CancellationToken cancellationToken)
    {
        LibraryCheckFinding Found(LibraryCheckGroup group, string code)
        {
            var finding = NewFinding(item, group, code, language, source, file.Path);
            result.Findings.Add(finding);
            return finding;
        }

        var presentFormats = external
            .Where(subtitle => SubtitleLanguageHelper.LanguageMatches(subtitle.Language, language))
            .Select(subtitle => SubtitleOutputModeHelper.NormalizeFormat(subtitle.Format))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var missingFormat = SubtitleOutputModeHelper
            .GetRequiredOutputFormats(source.Format, options.OutputMode)
            .FirstOrDefault(format => !presentFormats.Contains(format));
        if (missingFormat != null)
        {
            Found(LibraryCheckGroup.Missing, "no_format").Format = missingFormat.TrimStart('.');
        }

        var stale = await _snapshotService.GetStaleTargetLanguagesAsync(
            item.Media.Id, item.Type, [language], source.Snapshot, cancellationToken);
        if (stale.Count > 0)
        {
            Found(LibraryCheckGroup.Outdated, "source_changed");
        }

        var validation = await _qualityValidator.ValidateAsync(
            new SubtitleQualityValidationRequest
            {
                SourcePath = source.Path,
                TargetPath = file.Path,
                SourceLanguage = source.Language,
                TargetLanguage = language,
                OutputFormat = Path.GetExtension(file.Path)
            },
            cancellationToken);
        // A file that disappeared after it was listed leaves nothing to report on.
        if (validation.IssueTypes.Contains(SubtitleQualityIssueCodes.MissingSource) ||
            validation.IssueTypes.Contains(SubtitleQualityIssueCodes.MissingTarget))
        {
            throw new FileNotFoundException("A subtitle disappeared during the check.", file.Path);
        }

        // An empty source is already reported as a bad source.
        var issues = validation.IssueTypes
            .Where(code => code != SubtitleQualityIssueCodes.EmptySource)
            .ToList();
        var detail = validation.IsValid ? null : validation.Summary;
        IReadOnlyList<string> samples = validation.SampleLines;

        // The validator does not look for text that was copied over instead of translated.
        if (!issues.Contains(SubtitleQualityIssueCodes.ValidationError))
        {
            var echo = TranslationEchoGuard.AnalyzeSubtitles(
                await _subtitleService.ReadSubtitles(source.Path),
                await _subtitleService.ReadSubtitles(file.Path),
                source.Language,
                language);
            if (echo.IsMostlyEchoed)
            {
                issues.Insert(0, SubtitleQualityIssueCodes.UnchangedSourceText);
                detail = $"{echo.EchoedCount} of {echo.ComparableCount} comparable lines are the same as the source.";
                samples = echo.Samples;
            }
        }

        // One row per kind of problem.
        foreach (var issue in issues.DistinctBy(GroupOf))
        {
            var finding = Found(GroupOf(issue), issue);
            finding.SourceEntries = validation.SourceEntryCount;
            finding.TargetEntries = validation.TargetEntryCount;
            finding.Detail = detail;
            finding.Samples = samples.ToList();
        }
    }

    private async Task ReportSparseSourceAsync(
        MediaToCheck item,
        string sourcePath,
        Source? source,
        LibraryCheckResult result)
    {
        var entries = (await _subtitleService.ReadSubtitles(sourcePath)).Count;
        if (entries >= SubtitleExtractionService.MinimumDialogueEntries)
        {
            return;
        }

        var finding = NewFinding(item, LibraryCheckGroup.BadSource, "sparse_source", "", source);
        finding.SourceEntries = entries;
        result.Findings.Add(finding);
    }

    /// <summary>A source file too short to be translated from, when there is no other source.</summary>
    private static string? SparseSourcePath(List<Subtitles> external, CheckOptions options) =>
        external.FirstOrDefault(subtitle =>
            (options.AutoSource
                ? !options.TargetLanguages.Any(target =>
                    SubtitleLanguageHelper.LanguageMatches(subtitle.Language, target))
                : options.SourceLanguages.Any(language =>
                    SubtitleLanguageHelper.LanguageMatches(subtitle.Language, language))) &&
            !ExternalSubtitleCandidateHelper.IsSupplementalOrCommentary(subtitle) &&
            ExternalSubtitleCandidateHelper.IsSparseSubtitleFile(subtitle))?.Path;

    /// <summary>
    /// The file a language is judged by. Unlike translating, checking also takes a very short
    /// file: it is either a broken translation or as long as its short source.
    /// </summary>
    private static Subtitles? TargetFile(
        List<Subtitles> external,
        string language,
        IReadOnlySet<string> forcedDialogueOutputs) =>
        MediaSubtitleProcessor.SelectMainTargetSubtitle(
            external,
            language,
            SubtitleExtractionService.MinimumDialogueEntries,
            forcedDialogueOutputs) ??
        external.FirstOrDefault(subtitle =>
            SubtitleLanguageHelper.LanguageMatches(subtitle.Language, language) &&
            !ExternalSubtitleCandidateHelper.IsSupplementalOrCommentary(subtitle) &&
            !ExternalSubtitleCandidateHelper.IsLingarrExtractedArtifact(subtitle));

    private static LibraryCheckGroup GroupOf(string issueCode) => issueCode switch
    {
        SubtitleQualityIssueCodes.TooShort => LibraryCheckGroup.Incomplete,
        SubtitleQualityIssueCodes.TargetLanguageMismatch => LibraryCheckGroup.WrongLanguage,
        SubtitleQualityIssueCodes.UnchangedSourceText => LibraryCheckGroup.WrongLanguage,
        _ => LibraryCheckGroup.Formatting
    };

    private static LibraryCheckFinding NewFinding(
        MediaToCheck item,
        LibraryCheckGroup group,
        string code,
        string targetLanguage,
        Source? source,
        string? targetPath = null)
    {
        var identity = string.Join(
            '|',
            item.Type,
            item.Media.Id,
            targetLanguage,
            group,
            MediaSubtitleMatcher.NormalizePath(targetPath));
        return new LibraryCheckFinding
        {
            Id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)))[..16],
            Group = group,
            Code = code,
            MediaId = item.Media.Id,
            MediaType = item.Type,
            Title = item.Title,
            SourceLanguage = source?.Language,
            TargetLanguage = targetLanguage,
            TargetPath = targetPath
        };
    }

    private async Task<Source?> FindSourceAsync(
        MediaToCheck item,
        List<Subtitles> external,
        CheckOptions options,
        CancellationToken cancellationToken)
    {
        var resolved = await _snapshotService.ResolveExternalSourceWithAutoAsync(
            item.Media, external, options.AutoSource, options.TargetLanguages, cancellationToken);
        if (resolved != null && !ExternalSubtitleCandidateHelper.ShouldSkipAsPrimarySource(resolved.Subtitle))
        {
            return new Source(
                resolved.SourceLanguage,
                resolved.Subtitle.Path,
                resolved.Subtitle.Format,
                resolved.Snapshot,
                IsTemporary: false);
        }

        var readable = item.Embedded.Where(track => track.IsReadableSource()).ToList();
        var selection = await _sourceSelectionService.SelectPrimaryAsync(
            readable,
            options.SourceLanguages,
            allowCaptionFallback: !options.IgnoreCaptions,
            targetLanguages: options.AutoSource ? options.TargetLanguages : null,
            cancellationToken: cancellationToken,
            contentDurationSeconds: await SourceSelectionRuntime.ResolveAsync(
                _mediaDurationProvider, item.Media, readable, cancellationToken));
        var track = selection.SelectedSubtitle ??
                    item.Embedded.FirstOrDefault(candidate => candidate.HasUsableOcr());
        if (track == null)
        {
            return null;
        }

        var language = selection.SelectedSubtitle != null
            ? selection.MatchedLanguage
            : SubtitleLanguageHelper.NormalizeLanguageCode(track.Language);
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        var path = track.HasUsableOcr()
            ? track.OcrExtractedPath
            : await _extractionService.ExtractSubtitle(
                Path.Combine(item.Media.Path!, item.Media.FileName!),
                track.StreamIndex,
                Path.Combine(Path.GetTempPath(), "lingarr-library-check"),
                track.CodecName,
                language);
        if (path == null)
        {
            return null;
        }

        return new Source(
            language,
            path,
            track.GetReadableSourceFormat(),
            _snapshotService.CreateEmbeddedSnapshot(track, language),
            IsTemporary: !track.HasUsableOcr());
    }

    private async Task<CheckOptions> LoadOptionsAsync()
    {
        var sources = await _settingService.GetSettingAsJson<SourceLanguage>(
            SettingKeys.Translation.SourceLanguages);
        var targets = await _settingService.GetSettingAsJson<TargetLanguage>(
            SettingKeys.Translation.TargetLanguages);

        async Task<bool> IsOn(string key, bool fallback = false) =>
            bool.TryParse(await _settingService.GetSetting(key), out var value) ? value : fallback;

        return new CheckOptions(
            sources.Select(language => language.Code.ToLowerInvariant()).ToList(),
            targets.Select(language => language.Code.ToLowerInvariant()).ToList(),
            string.Equals(
                await _settingService.GetSetting(SettingKeys.Translation.SourceLanguageMode),
                "auto",
                StringComparison.OrdinalIgnoreCase),
            await IsOn(SettingKeys.Translation.IgnoreCaptions),
            await IsOn(SettingKeys.SubtitleValidation.SkipWhenTargetEmbedded, fallback: true),
            SubtitleOutputModeHelper.Parse(
                await _settingService.GetSetting(SettingKeys.Translation.SubtitleOutputMode)));
    }

    private async Task<List<MediaToCheck>> LoadCompletedMediaAsync(CancellationToken cancellationToken)
    {
        var movies = await _dbContext.Movies
            .AsNoTracking()
            .Include(movie => movie.EmbeddedSubtitles)
            .Where(movie => movie.TranslationState == TranslationState.Complete &&
                            !movie.ExcludeFromTranslation)
            .ToListAsync(cancellationToken);
        // Episodes of one season share it, which plain no-tracking queries refuse to load.
        var episodes = await _dbContext.Episodes
            .AsNoTrackingWithIdentityResolution()
            .Include(episode => episode.EmbeddedSubtitles)
            .Include(episode => episode.Season)
            .ThenInclude(season => season.Show)
            .Where(episode => episode.TranslationState == TranslationState.Complete &&
                              !episode.ExcludeFromTranslation)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

        return movies
            .Select(movie => new MediaToCheck(movie, MediaType.Movie, movie.Title, movie.EmbeddedSubtitles))
            .Concat(episodes.Select(episode => new MediaToCheck(
                episode,
                MediaType.Episode,
                $"{episode.Season.Show.Title} S{episode.Season.SeasonNumber:D2}E{episode.EpisodeNumber:D2}",
                episode.EmbeddedSubtitles)))
            .ToList();
    }

    private async Task<LibraryCheckResult?> LoadResultAsync()
    {
        var value = await _settingService.GetSetting(SettingKeys.SubtitleValidation.LibraryCheckResult);
        return string.IsNullOrWhiteSpace(value)
            ? null
            : JsonSerializer.Deserialize<LibraryCheckResult>(value, JsonOptions);
    }

    private async Task<HashSet<string>> LoadIgnoredAsync()
    {
        var value = await _settingService.GetSetting(SettingKeys.SubtitleValidation.LibraryCheckIgnored);
        return string.IsNullOrWhiteSpace(value)
            ? []
            : JsonSerializer.Deserialize<HashSet<string>>(value, JsonOptions) ?? [];
    }

    private Task SaveIgnoredAsync(HashSet<string> ids) =>
        _settingService.SetSetting(
            SettingKeys.SubtitleValidation.LibraryCheckIgnored,
            JsonSerializer.Serialize(ids, JsonOptions));
}
