using Lingarr.Server.Models.FileSystem;

namespace Lingarr.Server.Services.Subtitle;

internal enum SubtitleSourceHealthStatus
{
    Healthy,
    Empty,
    CorruptText
}

internal sealed record SubtitleSourceHealthAnalysis(
    SubtitleSourceHealthStatus Status,
    int TotalEntries,
    int MeaningfulEntries,
    int CorruptEntries,
    string Reason)
{
    public bool IsUsable => Status == SubtitleSourceHealthStatus.Healthy;
}

internal static class SubtitleSourceHealthAnalyzer
{
    private const int MinimumMeaningfulEntries = 50;
    private const int MinimumCorruptEntries = 10;
    private const double MinimumCorruptRatio = 0.10;

    public static SubtitleSourceHealthAnalysis Analyze(IReadOnlyList<SubtitleItem> subtitles)
    {
        var meaningfulEntries = subtitles
            .Select(subtitle => (Subtitle: subtitle, Text: GetTextForHealthAnalysis(subtitle)))
            .Where(entry => !string.IsNullOrWhiteSpace(entry.Text))
            .ToList();
        if (meaningfulEntries.Count < MinimumMeaningfulEntries)
        {
            return new SubtitleSourceHealthAnalysis(
                SubtitleSourceHealthStatus.Empty,
                subtitles.Count,
                meaningfulEntries.Count,
                0,
                $"Only {meaningfulEntries.Count} readable text entries were found.");
        }

        // Karaoke and letter-by-letter animation store one line as many touching frames. Counting
        // each frame would let a few animated screams or stutters condemn a readable track.
        var distinctLines = meaningfulEntries
            .Where((entry, index) => index == 0 || !IsNextAnimationFrame(meaningfulEntries[index - 1], entry))
            .Select(entry => entry.Text)
            .ToList();
        var corruptEntries = distinctLines.Count(SubtitleSemanticClassifier.IsLikelyCorruptText);
        var corruptRatio = (double)corruptEntries / distinctLines.Count;
        if (corruptEntries >= MinimumCorruptEntries && corruptRatio >= MinimumCorruptRatio)
        {
            return new SubtitleSourceHealthAnalysis(
                SubtitleSourceHealthStatus.CorruptText,
                subtitles.Count,
                meaningfulEntries.Count,
                corruptEntries,
                $"Detected {corruptEntries}/{distinctLines.Count} likely OCR or random-text entries.");
        }

        return new SubtitleSourceHealthAnalysis(
            SubtitleSourceHealthStatus.Healthy,
            subtitles.Count,
            meaningfulEntries.Count,
            corruptEntries,
            "Readable subtitle source.");
    }

    private static bool IsNextAnimationFrame(
        (SubtitleItem Subtitle, string Text) previous,
        (SubtitleItem Subtitle, string Text) current)
    {
        return current.Subtitle.StartTime <= previous.Subtitle.EndTime &&
               string.Equals(current.Text, previous.Text, StringComparison.Ordinal);
    }

    private static string GetTextForHealthAnalysis(SubtitleItem subtitle)
    {
        var lines = subtitle.PlaintextLines.Count > 0
            ? subtitle.PlaintextLines
            : subtitle.Lines;
        var rawText = string.Join(' ', lines).Trim();
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        if (subtitle.SsaDialogue != null ||
            subtitle.SsaFormat != null ||
            AssTextStructureParser.ContainsAssSyntax(lines) ||
            rawText.Contains('{', StringComparison.Ordinal))
        {
            rawText = SubtitleFormatterService.StripAssTagsAndDrawings(rawText);
        }

        if (string.IsNullOrWhiteSpace(rawText))
        {
            return string.Empty;
        }

        // ASS vector drawings (e.g. un-tagged or split coordinate lines like "m 0 0 l 10 0")
        // contain geometric command tokens rather than corrupt OCR text. Require an actual
        // drawing command token so repeated pure-digit OCR garbage still gets flagged.
        if (SubtitleFormatterService.ContainsAssDrawingTokens(rawText) &&
            SubtitleFormatterService.IsAssDrawingCommand(rawText))
        {
            return string.Empty;
        }

        return rawText;
    }
}
