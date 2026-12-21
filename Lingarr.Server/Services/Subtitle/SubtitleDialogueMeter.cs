using Lingarr.Core.Entities;
using Lingarr.Server.Models.FileSystem;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// Counts how many entries of a subtitle track are dialogue. The plain entry count cannot tell:
/// a karaoke opening is thousands of one-syllable entries, so a signs track can have more entries
/// than the dialogue track, and a dialogue track can be mostly karaoke.
/// </summary>
internal static class SubtitleDialogueMeter
{
    /// <summary>
    /// Below this share of distinct entries a track is mostly typesetting or karaoke, and only its
    /// distinct sentences are counted.
    /// </summary>
    private const double MinimumDistinctRatio = 0.5;

    private const int TimelineSections = 10;
    private const int MinimumSectionsWithDialogue = 5;
    private const int MinimumCharactersWithoutSpaces = 4;

    /// <summary>
    /// The number of dialogue entries, or 0 for a repetitive track whose sentences only cover part
    /// of the runtime: songs play at the start and the end, people talk throughout.
    /// </summary>
    public static int CountDialogue(IReadOnlyList<SubtitleItem> subtitles)
    {
        var entries = subtitles
            .Select(subtitle => (Text: GetVisibleText(subtitle), subtitle.StartTime))
            .Where(entry => entry.Text.Length > 0)
            .ToList();
        if (entries.Count == 0)
        {
            return 0;
        }

        var distinct = entries.DistinctBy(entry => entry.Text, StringComparer.Ordinal).ToList();
        if ((double)distinct.Count / entries.Count >= MinimumDistinctRatio)
        {
            return entries.Count;
        }

        var sentences = distinct.Where(entry => IsSentence(entry.Text)).ToList();
        return SpansTheRuntime(sentences.Select(entry => entry.StartTime), entries.Max(entry => entry.StartTime))
            ? sentences.Count
            : 0;
    }

    /// <summary>
    /// Stores what was measured on <paramref name="track"/>, tied to the media file it was read from.
    /// </summary>
    public static void Record(EmbeddedSubtitle track, IReadOnlyList<SubtitleItem> subtitles, string mediaFilePath)
    {
        if (!track.TryBindToMediaFile(mediaFilePath))
        {
            return;
        }

        track.EntryCount = subtitles.Count;
        track.DialogueEntryCount = CountDialogue(subtitles);
    }

    private static bool SpansTheRuntime(IEnumerable<int> startTimes, int lastStartTime)
    {
        if (lastStartTime <= 0)
        {
            return false;
        }

        return startTimes
            .Select(start => Math.Min(TimelineSections - 1, (int)((long)start * TimelineSections / lastStartTime)))
            .Distinct()
            .Count() >= MinimumSectionsWithDialogue;
    }

    /// <summary>More than one word, or a run of characters in a script that does not use spaces.</summary>
    private static bool IsSentence(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(word => word.Any(char.IsLetter))
            .ToList();
        return words.Count >= 2 ||
               (words.Count == 1 &&
                words[0].Length >= MinimumCharactersWithoutSpaces &&
                SubtitleScriptAnalyzer.Classify(words[0].First(char.IsLetter)) is
                    SubtitleScriptFamily.Han or SubtitleScriptFamily.Kana or SubtitleScriptFamily.Thai);
    }

    private static string GetVisibleText(SubtitleItem subtitle)
    {
        var lines = subtitle.PlaintextLines.Count > 0 ? subtitle.PlaintextLines : subtitle.Lines;
        var text = string.Join(' ', lines).Trim();
        return SubtitleFormatterService.ContainsAssDrawingTokens(text) &&
               SubtitleFormatterService.IsAssDrawingCommand(text)
            ? string.Empty
            : text;
    }
}
