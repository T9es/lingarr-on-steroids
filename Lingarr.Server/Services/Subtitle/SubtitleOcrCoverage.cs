using System.Globalization;
using System.Text.RegularExpressions;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// Compares where OCR output ends with where the subtitle track ends. The OCR tool can stop partway
/// and still report success, and the lines it did read then pass every quality check.
/// </summary>
public static partial class SubtitleOcrCoverage
{
    /// <summary>
    /// Complete output ends with the track. The margin allows for a few unreadable last images.
    /// </summary>
    private const double MinimumCoverage = 0.8;

    /// <summary>
    /// Whether the output ends well before the track. False when the end of the track is unknown.
    /// </summary>
    public static bool StopsEarly(string ocrPath, TimeSpan? trackEnd, out TimeSpan lastCueEnd)
    {
        lastCueEnd = TimeSpan.Zero;
        if (trackEnd is not { Ticks: > 0 })
        {
            return false;
        }

        foreach (var line in File.ReadLines(ocrPath))
        {
            var match = CueTimingRegex().Match(line);
            if (match.Success &&
                TimeSpan.TryParse(match.Groups[1].Value.Replace(',', '.'), CultureInfo.InvariantCulture, out var end) &&
                end > lastCueEnd)
            {
                lastCueEnd = end;
            }
        }

        // Output without any cue is reported by the quality check.
        return lastCueEnd > TimeSpan.Zero && lastCueEnd < trackEnd.Value * MinimumCoverage;
    }

    /// <summary>Parses a Matroska duration tag such as "00:23:46.120000000".</summary>
    public static TimeSpan? ParseTrackEnd(string? durationTag)
    {
        var match = DurationTagRegex().Match(durationTag ?? string.Empty);
        return match.Success && TimeSpan.TryParse(match.Value, CultureInfo.InvariantCulture, out var end)
            ? end
            : null;
    }

    [GeneratedRegex(@"-->\s*(\d{1,2}:\d{2}:\d{2}[,.]\d{1,3})")]
    private static partial Regex CueTimingRegex();

    // TimeSpan accepts at most seven decimals; the tag has nine.
    [GeneratedRegex(@"^\d{1,2}:\d{2}:\d{2}(\.\d{1,7})?")]
    private static partial Regex DurationTagRegex();
}
