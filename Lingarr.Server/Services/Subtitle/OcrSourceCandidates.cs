using Lingarr.Core.Entities;
using Lingarr.Core.Enum;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// Orders the image-based tracks worth running OCR on. Shared by the state check and the
/// processor, so a "waiting for OCR" state always means there is a track the processor will queue.
/// </summary>
internal static class OcrSourceCandidates
{
    public static bool HasPending(
        IReadOnlyCollection<EmbeddedSubtitle> tracks,
        IReadOnlyCollection<string> sourceLanguages,
        bool ignoreCaptions)
    {
        return Order(tracks, sourceLanguages, ignoreCaptions).Any(track =>
            track.OcrStatus is SubtitleOcrStatus.NotStarted
                or SubtitleOcrStatus.Queued
                or SubtitleOcrStatus.Processing ||
            (track.OcrStatus == SubtitleOcrStatus.Succeeded && !track.HasUsableOcr()));
    }

    public static bool HasBlocked(
        IReadOnlyCollection<EmbeddedSubtitle> tracks,
        IReadOnlyCollection<string> sourceLanguages,
        bool ignoreCaptions)
    {
        return Order(tracks, sourceLanguages, ignoreCaptions).Any(HasFailed);
    }

    /// <summary>
    /// Returns the candidates, best first. With no <paramref name="sourceLanguages"/> any language
    /// is accepted; otherwise tagged matches win and untagged tracks are the fallback, because an
    /// untagged track is often the only full dialogue track on a release.
    /// </summary>
    public static IReadOnlyList<EmbeddedSubtitle> Order(
        IReadOnlyCollection<EmbeddedSubtitle> tracks,
        IReadOnlyCollection<string> sourceLanguages,
        bool ignoreCaptions)
    {
        var accepted = tracks
            .Where(track => !track.IsTextBased)
            .Where(track => IsSupportedCodec(track.CodecName))
            .Where(track => !ignoreCaptions ||
                            !SubtitleLanguageHelper.IsCaptionSubtitleType(
                                SubtitleLanguageHelper.DetermineSubtitleType(track)))
            .ToList();

        if (sourceLanguages.Count > 0)
        {
            var matching = accepted
                .Where(track => sourceLanguages.Any(language =>
                    SubtitleLanguageHelper.LanguageMatchesEffective(track, language)))
                .ToList();
            accepted = matching.Count > 0 ? matching : accepted.Where(IsUntagged).ToList();
        }

        // Some releases only ship full dialogue as a forced or foreign-titled track. Those are used
        // when there is no ordinary track, or when OCR cannot run on any ordinary one (its language
        // is not supported, for example). A low-quality result does not count: the user can approve it.
        var ordinary = accepted.Where(track => !IsSupplemental(track)).ToList();
        var candidates = ordinary.All(track => track.OcrStatus == SubtitleOcrStatus.Failed) ? accepted : ordinary;

        return candidates
            .OrderBy(HasFailed)
            .ThenBy(IsSupplemental)
            .ThenByDescending(track => Score(track, sourceLanguages))
            .ThenBy(track => track.StreamIndex)
            .ToList();
    }

    private static int Score(EmbeddedSubtitle track, IReadOnlyCollection<string> sourceLanguages)
    {
        return sourceLanguages.Count == 0
            ? SubtitleLanguageHelper.ScoreSubtitleCandidate(track, track.Language)
            : sourceLanguages.Max(language => SubtitleLanguageHelper.ScoreSubtitleCandidate(track, language));
    }

    private static bool HasFailed(EmbeddedSubtitle track)
    {
        return track.OcrStatus is SubtitleOcrStatus.Failed or SubtitleOcrStatus.BlockedLowQuality;
    }

    private static bool IsSupplemental(EmbeddedSubtitle track)
    {
        return SubtitleLanguageHelper.IsSupplementalSubtitleType(
            SubtitleLanguageHelper.DetermineSubtitleType(track));
    }

    private static bool IsUntagged(EmbeddedSubtitle track)
    {
        return string.IsNullOrWhiteSpace(track.Language) ||
               track.Language.Equals("und", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSupportedCodec(string? codecName)
    {
        return string.Equals(codecName, "hdmv_pgs_subtitle", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(codecName, "pgssub", StringComparison.OrdinalIgnoreCase);
    }
}
