using Lingarr.Core.Entities;
using Lingarr.Server.Services.Subtitle;

namespace Lingarr.Server.Interfaces.Services.Subtitle;

public interface ISubtitleSourceSelectionService
{
    /// <summary>
    /// Selects the best primary source subtitle from candidates.
    /// When <paramref name="targetLanguages"/> is provided (auto mode), configured
    /// source language filtering is bypassed and translation quality scoring is used
    /// to evaluate candidates.
    /// When <paramref name="contentDurationSeconds"/> is provided, the sparse-track
    /// threshold scales with the media runtime so complete short-form dialogue tracks
    /// are not rejected; null keeps the legacy fixed threshold.
    /// </summary>
    Task<SubtitleSourceSelectionResult> SelectPrimaryAsync(
        IReadOnlyCollection<EmbeddedSubtitle> candidates,
        IReadOnlyList<string> configuredSourceLanguages,
        bool allowCaptionFallback,
        IReadOnlyList<string>? targetLanguages = null,
        CancellationToken cancellationToken = default,
        double? contentDurationSeconds = null);

    /// <summary>
    /// How good a source the language is for the best matching target; higher is better. Auto mode
    /// uses it to compare sources in different languages.
    /// </summary>
    double RankLanguage(string language, IReadOnlyList<string> targetLanguages);
}
