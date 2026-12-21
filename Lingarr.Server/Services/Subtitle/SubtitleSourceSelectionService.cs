using Lingarr.Core.Entities;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Interfaces.Services.Translation;
using Lingarr.Server.Models.FileSystem;

namespace Lingarr.Server.Services.Subtitle;

public class SubtitleSourceSelectionService : ISubtitleSourceSelectionService
{
    private const int LanguagePriorityBonus = 20;

    /// <summary>
    /// Score lead from which a language counts as the better source in auto mode. Closer languages
    /// are compared by the quality of their tracks instead.
    /// </summary>
    internal const double ClearlyBetterLanguageLead = 3;

    /// <summary>
    /// Added to English. The other tracks of a release are mostly translations of the English one,
    /// so even a closely related language carries its mistakes over.
    /// </summary>
    private const double EnglishPreference = 6;
    private const double MinimumAutoFallbackScore = 50.0;

    /// <summary>
    /// A track with at least this many times fewer dialogue entries than another track in the same
    /// language only holds part of the dialogue, whatever its title or flags say.
    /// </summary>
    private const int PartialTrackRatio = 3;

    private readonly ISubtitleService _subtitleService;
    private readonly ITranslationQualityScorer? _qualityScorer;
    private readonly ILogger<SubtitleSourceSelectionService> _logger;

    public SubtitleSourceSelectionService(
        ISubtitleService subtitleService,
        ILogger<SubtitleSourceSelectionService> logger,
        ITranslationQualityScorer? qualityScorer = null)
    {
        _subtitleService = subtitleService;
        _qualityScorer = qualityScorer;
        _logger = logger;
    }

    public async Task<SubtitleSourceSelectionResult> SelectPrimaryAsync(
        IReadOnlyCollection<EmbeddedSubtitle> candidates,
        IReadOnlyList<string> configuredSourceLanguages,
        bool allowCaptionFallback,
        IReadOnlyList<string>? targetLanguages = null,
        CancellationToken cancellationToken = default,
        double? contentDurationSeconds = null)
    {
        var isAutoMode = targetLanguages != null && targetLanguages.Count > 0;
        var minimumDialogueEntries =
            SubtitleExtractionService.GetMinimumDialogueEntries(contentDurationSeconds);

        var normalizedSourceLanguages = configuredSourceLanguages
            .Select(SubtitleLanguageHelper.NormalizeLanguageCode)
            .Where(language => !string.IsNullOrWhiteSpace(language))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var assessments = new List<SubtitleSourceCandidateAssessment>();
        
        // In auto mode, accept all candidates (don't require configured languages to be set)
        if (candidates.Count == 0)
        {
            return new SubtitleSourceSelectionResult { Assessments = assessments };
        }
        
        if (!isAutoMode && normalizedSourceLanguages.Count == 0)
        {
            return new SubtitleSourceSelectionResult { Assessments = assessments };
        }

        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            assessments.Add(await AssessCandidateAsync(
                candidate,
                normalizedSourceLanguages,
                isAutoMode,
                targetLanguages,
                cancellationToken,
                contentDurationSeconds));
        }

        RejectPartialTracks(assessments, allowCaptionFallback);

        // Auto mode compares tracks in different languages. Without this, equal tracks are decided by
        // their order in the file, and a Danish track listed first beats an English one.
        var languageScores = assessments
            .Where(assessment => isAutoMode && IsSelectable(assessment))
            .Select(assessment => assessment.MatchedLanguage!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                language => language,
                language => RankLanguage(language, targetLanguages!),
                StringComparer.OrdinalIgnoreCase);
        var bestLanguageByRole = assessments
            .Where(assessment => isAutoMode && IsSelectable(assessment))
            .GroupBy(assessment => assessment.Role)
            .ToDictionary(
                group => group.Key,
                group => group.Max(assessment => languageScores[assessment.MatchedLanguage!]));

        bool IsInBestLanguageGroup(SubtitleSourceCandidateAssessment assessment) =>
            isAutoMode &&
            languageScores[assessment.MatchedLanguage!] >
            bestLanguageByRole[assessment.Role] - ClearlyBetterLanguageLead;

        var primaryCandidates = assessments
            .Where(assessment => assessment.Role == SubtitleSourceCandidateRole.PrimaryFullDialogue);
        // The sparse gate already removed candidates below the duration-aware floor, so this
        // ordering only prefers candidates whose observed entry count meets that floor. Using
        // the same computed floor keeps the ordering consistent with the gate; with an unknown
        // duration the floor is the legacy constant, so behaviour is unchanged.
        var primary = primaryCandidates
            .OrderByDescending(IsInBestLanguageGroup)
            .ThenByDescending(assessment =>
                isAutoMode &&
                assessment.EntryCount.HasValue &&
                assessment.EntryCount.Value >= minimumDialogueEntries)
            .ThenByDescending(assessment => assessment.Score)
            .ThenBy(assessment => assessment.Subtitle.StreamIndex)
            .FirstOrDefault();

        if (primary != null)
        {
            return CreateResult(primary, assessments);
        }

        // Pathological ASS beats captions in the fallback phase: a signs dump is still
        // closer to usable dialogue than an SDH caption track. Captions are only used
        // when no pathological candidate exists.
        var pathologicalFallback = assessments
            .Where(assessment => assessment.Role == SubtitleSourceCandidateRole.PathologicalAssFallback)
            .OrderByDescending(IsInBestLanguageGroup)
            .ThenByDescending(assessment => assessment.Score)
            .ThenBy(assessment => assessment.Subtitle.StreamIndex)
            .FirstOrDefault();

        if (pathologicalFallback != null)
        {
            return CreateResult(pathologicalFallback, assessments);
        }

        if (allowCaptionFallback)
        {
            var captionFallback = assessments
                .Where(assessment => assessment.Role == SubtitleSourceCandidateRole.CaptionFallback)
                .OrderByDescending(IsInBestLanguageGroup)
                .ThenByDescending(assessment => assessment.Score)
                .ThenBy(assessment => assessment.Subtitle.StreamIndex)
                .FirstOrDefault();

            if (captionFallback != null)
            {
                return CreateResult(captionFallback, assessments);
            }
        }

        return new SubtitleSourceSelectionResult { Assessments = assessments };
    }

    /// <summary>
    /// Rejects tracks that only hold part of the dialogue (the lines spoken in another language,
    /// for example) when a much longer track exists in the same language. Only compares tracks
    /// that were read before, so an unread track is never judged.
    /// </summary>
    private static void RejectPartialTracks(
        List<SubtitleSourceCandidateAssessment> assessments,
        bool allowCaptionFallback)
    {
        var usable = assessments
            .Where(assessment => assessment.DialogueEntryCount > 0)
            .Where(assessment =>
                assessment.Role == SubtitleSourceCandidateRole.PrimaryFullDialogue ||
                (allowCaptionFallback && assessment.Role == SubtitleSourceCandidateRole.CaptionFallback))
            .ToList();

        foreach (var sameLanguage in usable.GroupBy(
                     assessment => assessment.MatchedLanguage,
                     StringComparer.OrdinalIgnoreCase))
        {
            var longest = sameLanguage.Max(assessment => assessment.DialogueEntryCount!.Value);
            foreach (var partial in sameLanguage.Where(assessment =>
                         assessment.DialogueEntryCount!.Value * PartialTrackRatio <= longest))
            {
                assessments[assessments.IndexOf(partial)] = partial with
                {
                    Role = SubtitleSourceCandidateRole.RejectedPartial,
                    Reason = $"Only {partial.DialogueEntryCount} dialogue entries, while another " +
                             $"'{partial.MatchedLanguage}' track has {longest}."
                };
            }
        }
    }

    private async Task<SubtitleSourceCandidateAssessment> AssessCandidateAsync(
        EmbeddedSubtitle candidate,
        IReadOnlyList<string> normalizedSourceLanguages,
        bool isAutoMode,
        IReadOnlyList<string>? targetLanguages = null,
        CancellationToken cancellationToken = default,
        double? contentDurationSeconds = null)
    {
        var minimumDialogueEntries =
            SubtitleExtractionService.GetMinimumDialogueEntries(contentDurationSeconds);

        var matchedLanguage = isAutoMode
            ? GetCandidateLanguage(candidate)
            : MatchConfiguredLanguage(candidate, normalizedSourceLanguages);

        if (string.IsNullOrWhiteSpace(matchedLanguage))
        {
            var declaredLanguage = candidate.Language ?? "unknown";
            var detectedLanguage = SubtitleLanguageHelper.GetEffectiveLanguage(candidate);
            var reason = string.IsNullOrWhiteSpace(detectedLanguage) ||
                         string.Equals(detectedLanguage, declaredLanguage, StringComparison.OrdinalIgnoreCase)
                ? "Language is not configured as a source language."
                : $"Language is not configured as a source language (declared '{declaredLanguage}', detected '{detectedLanguage}').";
            return new SubtitleSourceCandidateAssessment(
                candidate,
                candidate.IsReadableSource()
                    ? SubtitleSourceCandidateRole.RejectedLanguage
                    : SubtitleSourceCandidateRole.RejectedNonText,
                null,
                int.MinValue,
                null,
                reason);
        }

        if (isAutoMode && targetLanguages is { Count: > 0 } &&
            !targetLanguages.Any(targetLanguage =>
                !SubtitleLanguageHelper.LanguageMatches(matchedLanguage, targetLanguage)))
        {
            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.RejectedLanguage,
                matchedLanguage,
                int.MinValue,
                null,
                $"Auto mode: language '{matchedLanguage}' matches every configured target language.");
        }

        // In auto mode, check translation quality score against target languages
        if (isAutoMode && targetLanguages != null && targetLanguages.Count > 0)
        {
            var bestScore = ScoreLanguage(matchedLanguage, targetLanguages);
            if (bestScore < MinimumAutoFallbackScore)
            {
                return new SubtitleSourceCandidateAssessment(
                    candidate,
                    SubtitleSourceCandidateRole.RejectedLanguage,
                    matchedLanguage,
                    int.MinValue,
                    null,
                    $"Auto mode: language '{matchedLanguage}' scored {bestScore:F1} against targets, below minimum of {MinimumAutoFallbackScore}.");
            }
        }

        if (!candidate.IsReadableSource())
        {
            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.RejectedNonText,
                matchedLanguage,
                int.MinValue,
                null,
                "Subtitle stream is not text-based and has no usable OCR output.");
        }

        var entryCount = GetKnownEntryCount(candidate);
        var subtitleType = SubtitleLanguageHelper.DetermineSubtitleType(candidate, entryCount);

        if (entryCount.HasValue &&
            entryCount.Value >= 0 &&
            entryCount.Value < minimumDialogueEntries)
        {
            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.RejectedSparse,
                matchedLanguage,
                int.MinValue + 3,
                entryCount,
                $"Extracted source has only {entryCount.Value} dialogue entries.");
        }

        var subtitles = await ReadSourceAsync(candidate, cancellationToken);
        var health = subtitles == null ? null : SubtitleSourceHealthAnalyzer.Analyze(subtitles);
        var dialogueEntryCount = candidate.DialogueEntryCount ??
                                 (subtitles == null ? null : SubtitleDialogueMeter.CountDialogue(subtitles));
        if (health?.Status == SubtitleSourceHealthStatus.CorruptText)
        {
            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.RejectedCorrupt,
                matchedLanguage,
                int.MinValue + 5,
                entryCount,
                health.Reason);
        }

        var pathologicalAdjustment = await GetPathologicalScoreAdjustmentAsync(
            candidate,
            cancellationToken);
        if (string.Equals(subtitleType, SubtitleLanguageHelper.TypeCommentary, StringComparison.OrdinalIgnoreCase))
        {
            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.RejectedCommentary,
                matchedLanguage,
                int.MinValue + 5,
                entryCount,
                "Commentary subtitle streams are not valid dialogue sources.");
        }

        if (SubtitleLanguageHelper.IsSupplementalSubtitleType(subtitleType))
        {
            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.SupplementalForcedSigns,
                matchedLanguage,
                BuildScore(candidate, matchedLanguage, normalizedSourceLanguages, isAutoMode, pathologicalAdjustment.ScoreAdjustment),
                entryCount,
                "Forced/signs/songs subtitles are supplemental and cannot be primary sources.");
        }

        if (pathologicalAdjustment.IsPathological)
        {
            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.PathologicalAssFallback,
                matchedLanguage,
                BuildScore(candidate, matchedLanguage, normalizedSourceLanguages, isAutoMode, pathologicalAdjustment.ScoreAdjustment),
                entryCount,
                "ASS/SSA analysis detected drawing-heavy, duplicated, or fragmented source content; retained as a fallback.");
        }

        if (SubtitleLanguageHelper.IsForcedDialogueType(subtitleType))
        {
            var forcedDialogueScore = BuildScore(
                candidate,
                matchedLanguage,
                normalizedSourceLanguages,
                isAutoMode,
                pathologicalAdjustment.ScoreAdjustment);

            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.PrimaryFullDialogue,
                matchedLanguage,
                forcedDialogueScore,
                entryCount,
                "Forced-disposition track reclassified as full-dialogue based on entry count and title.",
                dialogueEntryCount);
        }

        var score = BuildScore(
            candidate,
            matchedLanguage,
            normalizedSourceLanguages,
            isAutoMode,
            pathologicalAdjustment.ScoreAdjustment);

        if (SubtitleLanguageHelper.IsCaptionSubtitleType(subtitleType))
        {
            return new SubtitleSourceCandidateAssessment(
                candidate,
                SubtitleSourceCandidateRole.CaptionFallback,
                matchedLanguage,
                score - 50,
                entryCount,
                "Caption/SDH source is available only as a fallback.",
                dialogueEntryCount);
        }

        return new SubtitleSourceCandidateAssessment(
            candidate,
            SubtitleSourceCandidateRole.PrimaryFullDialogue,
            matchedLanguage,
            score,
            entryCount,
            "Clean full-dialogue source candidate.",
            dialogueEntryCount);
    }

    private string? MatchConfiguredLanguage(
        EmbeddedSubtitle candidate,
        IReadOnlyList<string> normalizedSourceLanguages)
    {
        var effectiveLanguage = SubtitleLanguageHelper.GetEffectiveLanguage(candidate);
        if (string.IsNullOrWhiteSpace(effectiveLanguage))
        {
            return null;
        }

        foreach (var sourceLanguage in normalizedSourceLanguages)
        {
            if (SubtitleLanguageHelper.LanguageMatches(effectiveLanguage, sourceLanguage))
            {
                return sourceLanguage;
            }
        }

        return null;
    }

    private int BuildScore(
        EmbeddedSubtitle candidate,
        string matchedLanguage,
        IReadOnlyList<string> normalizedSourceLanguages,
        bool isAutoMode,
        int contentScoreAdjustment)
    {
        var score = SubtitleLanguageHelper.ScoreSubtitleCandidate(
            candidate,
            matchedLanguage,
            contentScoreAdjustment);

        // In auto mode, skip the configured-language priority bonus
        if (!isAutoMode)
        {
            var languageIndex = normalizedSourceLanguages
                .Select((language, index) => new { language, index })
                .FirstOrDefault(item => string.Equals(
                    item.language,
                    matchedLanguage,
                    StringComparison.OrdinalIgnoreCase))
                ?.index ?? normalizedSourceLanguages.Count;
            score += (normalizedSourceLanguages.Count - languageIndex) * LanguagePriorityBonus;
        }

        var normalizedFormat = candidate.GetReadableSourceFormat();
        if (normalizedFormat is ".srt" or ".vtt")
        {
            score += 20;
        }
        else if (normalizedFormat is ".ass" or ".ssa")
        {
            score -= 10;
        }

        return score;
    }

    /// <summary>
    /// Gets the candidate's language directly, without matching against configured languages.
    /// Used in auto mode when configured source languages should be ignored.
    /// </summary>
    private static string? GetCandidateLanguage(EmbeddedSubtitle candidate)
    {
        var effectiveLanguage = SubtitleLanguageHelper.GetEffectiveLanguage(candidate);
        if (string.IsNullOrWhiteSpace(effectiveLanguage) ||
            effectiveLanguage.Equals("und", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }
        return SubtitleLanguageHelper.NormalizeLanguageCode(effectiveLanguage);
    }

    private static bool IsSelectable(SubtitleSourceCandidateAssessment assessment)
    {
        return assessment.MatchedLanguage != null &&
               assessment.Role is SubtitleSourceCandidateRole.PrimaryFullDialogue
                   or SubtitleSourceCandidateRole.PathologicalAssFallback
                   or SubtitleSourceCandidateRole.CaptionFallback;
    }

    /// <inheritdoc />
    public double RankLanguage(string language, IReadOnlyList<string> targetLanguages)
    {
        var score = ScoreLanguage(language, targetLanguages);
        return SubtitleLanguageHelper.LanguageMatches(language, "en") ? score + EnglishPreference : score;
    }

    /// <summary>
    /// Scores a language against all target languages using the translation quality scorer.
    /// Returns the best (highest) score found, or 0 if scoring is unavailable.
    /// </summary>
    private double ScoreLanguage(string language, IReadOnlyList<string> targetLanguages)
    {
        if (_qualityScorer == null)
        {
            return MinimumAutoFallbackScore; // No scorer available — accept all candidates
        }

        var bestScore = 0.0;
        foreach (var target in targetLanguages)
        {
            if (SubtitleLanguageHelper.LanguageMatches(language, target))
            {
                continue;
            }

            var score = _qualityScorer.ScoreDirection(language, target);
            if (score.HasValue && score.Value > bestScore)
            {
                bestScore = score.Value;
            }
        }
        return bestScore;
    }

    private int? GetKnownEntryCount(EmbeddedSubtitle candidate)
    {
        try
        {
            return candidate.GetKnownEntryCount();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(
                ex,
                "Failed to count subtitle entries for stream {StreamIndex}",
                candidate.StreamIndex);
            return null;
        }
    }

    private async Task<IReadOnlyList<SubtitleItem>?> ReadSourceAsync(
        EmbeddedSubtitle candidate,
        CancellationToken cancellationToken)
    {
        var readablePath = candidate.GetReadableSourcePath();
        if (string.IsNullOrWhiteSpace(readablePath) || !File.Exists(readablePath))
        {
            return null;
        }

        try
        {
            var subtitles = await _subtitleService.ReadSubtitles(readablePath);
            cancellationToken.ThrowIfCancellationRequested();
            return subtitles;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(
                ex,
                "Failed to read subtitle source for stream {StreamIndex} at {Path}. Continuing with metadata heuristics.",
                candidate.StreamIndex,
                readablePath);
            return null;
        }
    }

    private async Task<(bool IsPathological, int ScoreAdjustment)> GetPathologicalScoreAdjustmentAsync(
        EmbeddedSubtitle candidate,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(candidate.ExtractedPath) ||
            !File.Exists(candidate.ExtractedPath) ||
            !SubtitleOutputModeHelper.IsAssFormat(candidate.CodecName))
        {
            return (false, 0);
        }

        try
        {
            var analysis = await AssSubtitleSourceAnalyzer.AnalyzeExtractedSubtitleAsync(
                candidate,
                _subtitleService,
                cancellationToken);
            if (analysis == null)
            {
                return (false, 0);
            }

            if (analysis.IsPathological)
            {
                _logger.LogWarning(
                    "Penalizing embedded subtitle stream {StreamIndex} ({Title}) as pathological fallback: drawingEvents={DrawingEvents}, translatableEvents={TranslatableEvents}, duplicateRatio={DuplicateRatio:F2}, avgProviderChars={AverageChars:F2}",
                    candidate.StreamIndex,
                    candidate.Title ?? candidate.CodecName,
                    analysis.DrawingEvents,
                    analysis.TranslatableEvents,
                    analysis.DuplicateRatio,
                    analysis.AverageProviderCharsPerTranslatableCue);
            }

            return (analysis.IsPathological, analysis.ContentScoreAdjustment);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(
                ex,
                "Failed to analyze extracted subtitle stream {StreamIndex} at {Path}. Continuing with metadata heuristics.",
                candidate.StreamIndex,
                candidate.ExtractedPath);
            return (false, 0);
        }
    }

    private static SubtitleSourceSelectionResult CreateResult(
        SubtitleSourceCandidateAssessment selected,
        IReadOnlyList<SubtitleSourceCandidateAssessment> assessments)
    {
        return new SubtitleSourceSelectionResult
        {
            SelectedSubtitle = selected.Subtitle,
            MatchedLanguage = selected.MatchedLanguage ?? string.Empty,
            SelectedRole = selected.Role,
            Assessments = assessments
        };
    }
}
