using System.Globalization;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Interfaces.Services.Translation;
using Microsoft.EntityFrameworkCore;

namespace Lingarr.Server.Services.Subtitle;

public class SubtitleLanguageDetectionService : ISubtitleLanguageDetectionService
{
    private readonly LingarrDbContext _dbContext;
    private readonly ISettingService _settingService;
    private readonly ITranslationServiceFactory _translationServiceFactory;
    private readonly ILogger<SubtitleLanguageDetectionService> _logger;

    /// <summary>Fewer lines than this in the whole track are not enough to tell.</summary>
    private const int MinimumLinesForDetection = 10;

    /// <summary>Enough lines to stop reading more of the media file.</summary>
    private const int SufficientLines = 40;

    private const int ProviderSampleLines = 12;
    private const int ProviderSampleLineLength = 200;
    private const int MinimumWordsPerSampleLine = 3;
    private const double DetectedConfidence = 0.95;
    private const string UndeterminedMethod = "undetermined";

    /// <summary>Openings are often songs or silence, so lines are read from across the runtime.</summary>
    private static readonly double[] SamplePositions = [0.2, 0.45, 0.7];

    private static readonly TimeSpan SampleWindow = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan SampleTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan FullReadTimeout = TimeSpan.FromMinutes(5);

    private readonly IMediaDurationProvider? _durationProvider;

    public SubtitleLanguageDetectionService(
        LingarrDbContext dbContext,
        ISettingService settingService,
        ITranslationServiceFactory translationServiceFactory,
        ILogger<SubtitleLanguageDetectionService> logger,
        IMediaDurationProvider? durationProvider = null)
    {
        _durationProvider = durationProvider;
        _dbContext = dbContext;
        _settingService = settingService;
        _translationServiceFactory = translationServiceFactory;
        _logger = logger;
    }

    public async Task<int> DetectUnknownLanguagesAsync(
        int? movieId = null,
        int? episodeId = null,
        CancellationToken ct = default)
    {
        var untaggedStreams = await QueryUntaggedStreamsAsync(movieId, episodeId);
        if (untaggedStreams.Count == 0)
        {
            return 0;
        }

        var detectableStreams = await FilterDetectableStreamsAsync(untaggedStreams, ct);
        if (detectableStreams.Count == 0)
        {
            return 0;
        }

        var maxBatchSize = await GetMaxBatchSizeAsync();
        var totalUpdated = 0;

        foreach (var batch in Chunk(detectableStreams, maxBatchSize))
        {
            ct.ThrowIfCancellationRequested();

            var (samples, identified) = await IdentifyOfflineAsync(batch, ct);
            totalUpdated += identified;
            if (samples.Count > 0)
            {
                totalUpdated += await DetectBatchAsync(samples, batch, ct);
            }
        }

        return totalUpdated;
    }

    private async Task<List<EmbeddedSubtitle>> QueryUntaggedStreamsAsync(int? movieId, int? episodeId)
    {
        IQueryable<EmbeddedSubtitle> query = _dbContext.EmbeddedSubtitles
            .Where(s => s.IsTextBased)
            .Where(s => s.Language == null || s.Language == "" || s.Language == "und");

        if (movieId.HasValue)
        {
            query = query.Where(s => s.MovieId == movieId.Value);
        }
        else if (episodeId.HasValue)
        {
            query = query.Where(s => s.EpisodeId == episodeId.Value);
        }

        return await query.ToListAsync();
    }

    private async Task<List<(EmbeddedSubtitle Subtitle, string MediaPath)>> FilterDetectableStreamsAsync(
        List<EmbeddedSubtitle> streams, CancellationToken ct)
    {
        var result = new List<(EmbeddedSubtitle Subtitle, string MediaPath)>(streams.Count);

        foreach (var stream in streams)
        {
            var mediaPath = await ResolveMediaPathAsync(stream);
            if (mediaPath == null)
            {
                _logger.LogDebug(
                    "Skipping untagged stream {StreamIndex}: media file not found for MovieId={MovieId}, EpisodeId={EpisodeId}",
                    stream.StreamIndex, stream.MovieId, stream.EpisodeId);
                continue;
            }

            if (!File.Exists(mediaPath))
            {
                _logger.LogDebug(
                    "Skipping untagged stream {StreamIndex}: media file does not exist at {Path}",
                    stream.StreamIndex, mediaPath);
                continue;
            }

            if (stream.LanguageCheckedAt != null &&
                stream.LanguageDetectionVersion == SubtitleLanguageHelper.CurrentLanguageDetectionVersion &&
                stream.MeasuredMediaFingerprint != null &&
                stream.MeasuredMediaFingerprint == MediaFileFingerprint.Create(mediaPath))
            {
                continue;
            }

            result.Add((stream, mediaPath));
        }

        return result;
    }

    private async Task<string?> ResolveMediaPathAsync(EmbeddedSubtitle subtitle)
    {
        if (subtitle.MovieId.HasValue)
        {
            var movie = await _dbContext.Movies.FindAsync(subtitle.MovieId.Value);
            if (movie == null || string.IsNullOrEmpty(movie.Path) || string.IsNullOrEmpty(movie.FileName))
            {
                return null;
            }

            return MediaFileResolver.Resolve(movie.Path, movie.FileName);
        }

        if (subtitle.EpisodeId.HasValue)
        {
            var episode = await _dbContext.Episodes.FindAsync(subtitle.EpisodeId.Value);
            if (episode == null || string.IsNullOrEmpty(episode.Path) || string.IsNullOrEmpty(episode.FileName))
            {
                return null;
            }

            return MediaFileResolver.Resolve(episode.Path, episode.FileName);
        }

        return null;
    }

    private async Task<int> GetMaxBatchSizeAsync()
    {
        var batchSetting = await _settingService.GetSetting(SettingKeys.Translation.MaxBatchSize);
        return int.TryParse(batchSetting, out var size) && size > 0 ? size : 120;
    }

    /// <summary>
    /// Identifies what the word lists can, and returns samples of the remaining tracks for the
    /// provider. Results are stored, so a track is only read again when its file changes.
    /// </summary>
    private async Task<(Dictionary<int, string> Samples, int Identified)> IdentifyOfflineAsync(
        List<(EmbeddedSubtitle Subtitle, string MediaPath)> batch,
        CancellationToken ct)
    {
        var samples = new Dictionary<int, string>();
        var identified = new List<EmbeddedSubtitle>();

        foreach (var (subtitle, mediaPath) in batch)
        {
            ct.ThrowIfCancellationRequested();

            var lines = await ReadSampleLinesAsync(mediaPath, subtitle.StreamIndex, ct);
            if (lines == null)
            {
                // The file could not be read. That says nothing about the track, so try again later.
                continue;
            }

            subtitle.TryBindToMediaFile(mediaPath);
            if (lines.Count < MinimumLinesForDetection)
            {
                StoreResult(subtitle, null, "insufficient-sample", $"The track only has {lines.Count} readable lines.");
                continue;
            }

            if (SubtitleScriptAnalyzer.Identify(lines) is { } language)
            {
                StoreResult(subtitle, language, "function-words", $"Identified from {lines.Count} sampled lines.");
                identified.Add(subtitle);
                continue;
            }

            var builder = new StringBuilder();
            builder.AppendLine($"Stream {subtitle.StreamIndex}:");
            foreach (var line in SelectProviderSample(lines))
            {
                builder.AppendLine($"  {line}");
            }

            samples[subtitle.StreamIndex] = builder.ToString();
        }

        await _dbContext.SaveTrackMeasurementsAsync(_logger);
        await InvalidateStoredMediaStatesAsync(identified, ct);
        return (samples, identified.Count);
    }

    /// <summary>
    /// Picks the lines the provider judges the language by: spread over the track, without drawing
    /// commands and repeats, and sentences rather than names or single karaoke syllables when there are any.
    /// </summary>
    internal static List<string> SelectProviderSample(IEnumerable<string> lines)
    {
        var readableLines = lines
            .Where(line => line.Any(char.IsLetter) && !SubtitleFormatterService.IsAssDrawingCommand(line))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var sentences = readableLines
            .Where(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length >= MinimumWordsPerSampleLine)
            .ToList();
        var candidates = sentences.Count > 0 ? sentences : readableLines;
        var step = Math.Max(1, candidates.Count / ProviderSampleLines);

        return candidates
            .Where((_, index) => index % step == 0)
            .Take(ProviderSampleLines)
            .Select(line => line.Length <= ProviderSampleLineLength ? line : line[..ProviderSampleLineLength])
            .ToList();
    }

    /// <summary>
    /// Stores the result next to the container tag instead of replacing it. A sync reads the tag
    /// from the file again, and a language that changes back marks finished translations as outdated.
    /// </summary>
    private void StoreResult(EmbeddedSubtitle subtitle, string? language, string method, string evidence)
    {
        subtitle.DetectedLanguage = language;
        subtitle.DetectedLanguageConfidence = language == null ? null : DetectedConfidence;
        subtitle.LanguageDetectionMethod = method;
        subtitle.LanguageDetectionEvidence = evidence;
        subtitle.LanguageDetectionVersion = SubtitleLanguageHelper.CurrentLanguageDetectionVersion;
        subtitle.LanguageCheckedAt = DateTime.UtcNow;

        _logger.LogInformation(
            "Language of untagged stream {StreamIndex} (MovieId={MovieId}, EpisodeId={EpisodeId}): {Language} ({Method}: {Evidence})",
            subtitle.StreamIndex, subtitle.MovieId, subtitle.EpisodeId, language ?? "unknown", method, evidence);
    }

    /// <summary>
    /// Reads lines from a few points of the track, or the whole track when those hold too few.
    /// Returns null when the media file could not be read.
    /// </summary>
    private async Task<List<string>?> ReadSampleLinesAsync(string mediaPath, int streamIndex, CancellationToken ct)
    {
        var lines = new List<string>();
        var durationSeconds = _durationProvider == null
            ? null
            : await _durationProvider.GetDurationSecondsAsync(mediaPath, ct);
        if (durationSeconds > SampleWindow.TotalSeconds * SamplePositions.Length)
        {
            foreach (var position in SamplePositions)
            {
                lines.AddRange(await ExtractLinesAsync(
                    mediaPath, streamIndex, TimeSpan.FromSeconds(durationSeconds.Value * position), ct) ?? []);
            }

            if (lines.Count >= SufficientLines)
            {
                return lines;
            }
        }

        return await ExtractLinesAsync(mediaPath, streamIndex, start: null, ct) ??
               (lines.Count >= MinimumLinesForDetection ? lines : null);
    }

    private async Task<List<string>?> ExtractLinesAsync(
        string mediaPath,
        int streamIndex,
        TimeSpan? start,
        CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "ffmpeg",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8
        };
        List<string> arguments = ["-v", "error", "-nostdin"];
        if (start.HasValue)
        {
            arguments.AddRange([
                "-ss", start.Value.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture),
                "-t", SampleWindow.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture)
            ]);
        }

        arguments.AddRange(["-i", mediaPath, "-map", $"0:s:{streamIndex}", "-f", "srt", "-"]);
        arguments.ForEach(startInfo.ArgumentList.Add);

        try
        {
            var result = await ChildProcessRunner.RunAsync(
                startInfo,
                start.HasValue ? SampleTimeout : FullReadTimeout,
                ct);

            return result.TimedOut || result.ExitCode != 0
                ? null
                : ParseSrtLines(result.StandardOutput);
        }
        catch (OperationCanceledException)
        {
            // Cancellation must reach the job, not be reported as an unreadable stream.
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex,
                "Failed to extract sample from stream {StreamIndex} in {Path}",
                streamIndex, Path.GetFileName(mediaPath));
            return null;
        }
    }

    internal static List<string> ParseSrtLines(string srtContent)
    {
        var lines = new List<string>();
        var blocks = srtContent.ReplaceLineEndings("\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries);

        foreach (var block in blocks)
        {
            var blockLines = block.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (blockLines.Length < 3)
            {
                continue;
            }

            for (var i = 2; i < blockLines.Length; i++)
            {
                var trimmed = SubtitleFormatterService.RemoveMarkup(blockLines[i]);
                if (!string.IsNullOrEmpty(trimmed))
                {
                    lines.Add(trimmed);
                }
            }
        }

        return lines;
    }

    private async Task<int> DetectBatchAsync(
        Dictionary<int, string> samples,
        List<(EmbeddedSubtitle Subtitle, string MediaPath)> batch,
        CancellationToken ct)
    {
        if (samples.Count == 0)
        {
            return 0;
        }

        var serviceType = await _settingService.GetSetting(SettingKeys.Translation.ServiceType);
        if (string.IsNullOrEmpty(serviceType))
        {
            _logger.LogWarning("No translation service configured; skipping language detection");
            return 0;
        }

        ITranslationService translationService;
        try
        {
            translationService = _translationServiceFactory.CreateTranslationService(serviceType);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(ex,
                "Cannot create translation service '{ServiceType}' for language detection; skipping",
                serviceType);
            return 0;
        }

        var prompt = BuildDetectionPrompt(samples);

        string response;
        try
        {
            response = await translationService.TranslateAsync(
                prompt, "en", "en", null, null, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "AI language detection request failed; streams will remain untagged");
            return 0;
        }

        if (string.IsNullOrWhiteSpace(response))
        {
            _logger.LogWarning("AI language detection returned empty response; streams will remain untagged");
            return 0;
        }

        var detections = ParseDetectionResponse(response);

        var updated = new List<EmbeddedSubtitle>();
        foreach (var (streamIndex, languageCode) in detections)
        {
            var match = batch.Find(b => b.Subtitle.StreamIndex == streamIndex);
            if (match.Subtitle == null)
            {
                continue;
            }

            if (!SubtitleLanguageHelper.TryNormalizeKnownLanguageCode(languageCode, out var normalized))
            {
                _logger.LogWarning(
                    "AI detected unknown language code '{Code}' for stream {StreamIndex}; skipping update",
                    languageCode, streamIndex);
                continue;
            }

            StoreResult(match.Subtitle, normalized, "llm-batch", "Identified by the translation provider.");
            updated.Add(match.Subtitle);
        }

        // Only stored once the provider has answered, so an outage does not settle the question.
        foreach (var (subtitle, _) in batch.Where(item =>
                     samples.ContainsKey(item.Subtitle.StreamIndex) && !updated.Contains(item.Subtitle)))
        {
            StoreResult(subtitle, null, UndeterminedMethod, "Neither the word lists nor the provider could tell.");
        }

        await _dbContext.SaveTrackMeasurementsAsync(_logger);
        await InvalidateStoredMediaStatesAsync(updated, ct);

        return updated.Count;
    }

    /// <summary>
    /// Marks the affected media rows for a state refresh. Tagging a stream changes which
    /// subtitle the state machine considers usable, and the media row keeps its old state
    /// until a settings version mismatch makes automation recompute it. Finished media is left
    /// alone: learning a track's name is no reason to translate it again.
    /// </summary>
    private async Task InvalidateStoredMediaStatesAsync(
        IReadOnlyCollection<EmbeddedSubtitle> subtitles,
        CancellationToken ct)
    {
        var movieIds = subtitles.Where(subtitle => subtitle.MovieId.HasValue)
            .Select(subtitle => subtitle.MovieId!.Value).ToHashSet();
        var episodeIds = subtitles.Where(subtitle => subtitle.EpisodeId.HasValue)
            .Select(subtitle => subtitle.EpisodeId!.Value).ToHashSet();
        if (movieIds.Count == 0 && episodeIds.Count == 0)
        {
            return;
        }

        var movies = movieIds.Count == 0
            ? new List<Movie>()
            : await _dbContext.Movies
                .Where(movie => movieIds.Contains(movie.Id))
                .Where(movie => movie.TranslationState != TranslationState.Complete)
                .ToListAsync(ct);
        foreach (var movie in movies)
        {
            movie.StateSettingsVersion = 0;
        }

        var episodes = episodeIds.Count == 0
            ? new List<Episode>()
            : await _dbContext.Episodes
                .Where(episode => episodeIds.Contains(episode.Id))
                .Where(episode => episode.TranslationState != TranslationState.Complete)
                .ToListAsync(ct);
        foreach (var episode in episodes)
        {
            episode.StateSettingsVersion = 0;
        }

        await _dbContext.SaveChangesAsync(ct);
        _logger.LogInformation(
            "Invalidated stored translation state for newly tagged streams: {MovieCount} movies, {EpisodeCount} episodes",
            movies.Count,
            episodes.Count);
    }

    private static string BuildDetectionPrompt(Dictionary<int, string> samples)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Detect the language of each subtitle sample below. " +
                       "Respond with ONLY a JSON array of objects with \"stream_index\" (integer) and " +
                       "\"language_code\" (ISO 639-2 two-letter code, e.g. \"en\", \"ja\", \"de\"). " +
                       "Use \"und\" if the language cannot be determined.");
        sb.AppendLine();
        sb.AppendLine("Do not include any explanation, markdown formatting, or code fences. " +
                       "Return ONLY the raw JSON array.");
        sb.AppendLine();

        foreach (var (streamIndex, sample) in samples)
        {
            sb.AppendLine(sample);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static Dictionary<int, string> ParseDetectionResponse(string response)
    {
        var result = new Dictionary<int, string>();

        var json = response.Trim();
        var fenceStart = json.IndexOf("```", StringComparison.Ordinal);
        if (fenceStart >= 0)
        {
            var afterFence = json.IndexOf('\n', fenceStart);
            if (afterFence < 0)
            {
                afterFence = fenceStart + 3;
            }

            var fenceEnd = json.LastIndexOf("```", StringComparison.Ordinal);
            if (fenceEnd > afterFence)
            {
                json = json.Substring(afterFence + 1, fenceEnd - afterFence - 1).Trim();
            }
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in root.EnumerateArray())
                {
                    if (!element.TryGetProperty("stream_index", out var indexProp) ||
                        !element.TryGetProperty("language_code", out var codeProp))
                    {
                        continue;
                    }

                    var streamIndex = indexProp.GetInt32();
                    var languageCode = codeProp.GetString() ?? "und";

                    result[streamIndex] = languageCode;
                }
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("detections", out var detections) &&
                    detections.ValueKind == JsonValueKind.Array)
                {
                    foreach (var element in detections.EnumerateArray())
                    {
                        if (!element.TryGetProperty("stream_index", out var indexProp) ||
                            !element.TryGetProperty("language_code", out var codeProp))
                        {
                            continue;
                        }

                        var streamIndex = indexProp.GetInt32();
                        var languageCode = codeProp.GetString() ?? "und";

                        result[streamIndex] = languageCode;
                    }
                }
                else
                {
                    foreach (var property in root.EnumerateObject())
                    {
                        if (int.TryParse(property.Name, out var streamIndex) &&
                            property.Value.ValueKind == JsonValueKind.String)
                        {
                            result[streamIndex] = property.Value.GetString() ?? "und";
                        }
                    }
                }
            }
        }
        catch (JsonException)
        {
            var lines = response.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                if (trimmed.StartsWith("{") && trimmed.EndsWith("}"))
                {
                    var inner = trimmed.Trim('{', '}');
                    var parts = inner.Split(',');
                    int? streamIndex = null;
                    string? langCode = null;

                    foreach (var part in parts)
                    {
                        var kv = part.Split(':', 2);
                        if (kv.Length != 2)
                        {
                            continue;
                        }

                        var key = kv[0].Trim().Trim('"');
                        var value = kv[1].Trim().Trim('"', ',', ' ');

                        if (key == "stream_index" && int.TryParse(value, out var idx))
                        {
                            streamIndex = idx;
                        }
                        else if (key == "language_code")
                        {
                            langCode = value;
                        }
                    }

                    if (streamIndex.HasValue && langCode != null)
                    {
                        result[streamIndex.Value] = langCode;
                    }
                }
            }
        }

        return result;
    }

    private static List<List<T>> Chunk<T>(List<T> source, int chunkSize)
    {
        var chunks = new List<List<T>>(source.Count / chunkSize + 1);
        for (var i = 0; i < source.Count; i += chunkSize)
        {
            chunks.Add(source.GetRange(i, Math.Min(chunkSize, source.Count - i)));
        }

        return chunks;
    }
}