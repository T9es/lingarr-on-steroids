using Lingarr.Core.Entities;

namespace Lingarr.Server.Services.Subtitle;

internal static class EmbeddedTargetSubtitleHelper
{
    private const int MinimumFullDialogueScore = 30;

    /// <summary>
    /// The embedded tracks that can count as a finished translation. With "skip when embedded" off,
    /// the tracks that came with the video do not, but the ones Lingarr added still do: otherwise
    /// every run would translate the same video again.
    /// </summary>
    public static IReadOnlyCollection<EmbeddedSubtitle> SelectTargetCandidates(
        IReadOnlyCollection<EmbeddedSubtitle> embeddedSubtitles,
        bool skipWhenTargetEmbedded) =>
        embeddedSubtitles
            .Where(track => LingarrTrackName.IsLingarrTrack(track.Title)
                ? !LingarrTrackName.IsSupplemental(track.Title)
                : skipWhenTargetEmbedded)
            .ToList();

    public static HashSet<string> GetSatisfiedTargetLanguages(
        IReadOnlyCollection<EmbeddedSubtitle> embeddedSubtitles,
        IReadOnlyCollection<string> targetLanguages)
    {
        var satisfiedLanguages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var embeddedSubtitle in embeddedSubtitles)
        {
            if (!IsQualifiedTarget(embeddedSubtitle, targetLanguages, out var targetLanguage))
            {
                continue;
            }

            satisfiedLanguages.Add(targetLanguage);
        }

        return satisfiedLanguages;
    }

    public static bool IsSatisfiedTargetLanguage(
        IReadOnlySet<string> satisfiedTargetLanguages,
        string targetLanguage)
    {
        var normalizedTargetLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(targetLanguage);
        return !string.IsNullOrWhiteSpace(normalizedTargetLanguage) &&
               satisfiedTargetLanguages.Contains(normalizedTargetLanguage);
    }

    private static bool IsQualifiedTarget(
        EmbeddedSubtitle embeddedSubtitle,
        IReadOnlyCollection<string> targetLanguages,
        out string normalizedTargetLanguage)
    {
        normalizedTargetLanguage = string.Empty;

        if (!embeddedSubtitle.IsTextBased || SubtitleLanguageHelper.GetEffectiveLanguage(embeddedSubtitle) == null)
        {
            return false;
        }

        foreach (var targetLanguage in targetLanguages)
        {
            if (!SubtitleLanguageHelper.LanguageMatchesEffective(embeddedSubtitle, targetLanguage))
            {
                continue;
            }

            if (!LingarrTrackName.IsLingarrTrack(embeddedSubtitle.Title) &&
                SubtitleLanguageHelper.ScoreSubtitleCandidate(embeddedSubtitle, targetLanguage) < MinimumFullDialogueScore)
            {
                return false;
            }

            normalizedTargetLanguage = SubtitleLanguageHelper.NormalizeLanguageCode(targetLanguage) ?? string.Empty;
            return !string.IsNullOrWhiteSpace(normalizedTargetLanguage);
        }

        return false;
    }
}
