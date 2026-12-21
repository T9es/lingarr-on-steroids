using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Entities;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services.Subtitle;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public class SubtitleDialogueMeterTests
{
    private const int EpisodeMilliseconds = 1_400_000;

    [Fact]
    public void CountDialogue_ForOrdinaryDialogue_CountsEveryEntry()
    {
        Assert.Equal(300, SubtitleDialogueMeter.CountDialogue(Dialogue(300)));
    }

    [Fact]
    public void CountDialogue_ForDialogueBuriedInKaraoke_CountsOnlyTheDialogue()
    {
        var track = Karaoke(5_000).Concat(Dialogue(240)).ToList();

        Assert.Equal(240, SubtitleDialogueMeter.CountDialogue(track));
    }

    [Fact]
    public void CountDialogue_ForKaraokeAndAFewSigns_IsZero()
    {
        var track = Karaoke(5_000)
            .Concat(Enumerable.Range(0, 20).Select(index => Item($"Opening verse number {index}", index * 1_000)))
            .ToList();

        Assert.Equal(0, SubtitleDialogueMeter.CountDialogue(track));
    }

    [Fact]
    public void CountDialogue_IgnoresDrawings()
    {
        var track = Dialogue(100)
            .Concat(Enumerable.Range(0, 400).Select(index => Item($"m {index} 0 l 100 0 100 {index} 0 100", index)))
            .ToList();

        Assert.Equal(100, SubtitleDialogueMeter.CountDialogue(track));
    }

    [Fact]
    public void CountDialogue_ForScriptsWithoutSpaces_CountsSentences()
    {
        var track = Karaoke(1_000)
            .Concat(Enumerable.Range(0, 100).Select(index =>
                Item($"これは練習の文{(char)(0x4E00 + index)}", index * EpisodeMilliseconds / 100)))
            .ToList();

        Assert.Equal(100, SubtitleDialogueMeter.CountDialogue(track));
    }

    [Fact]
    public void Record_WhenTheMediaFileIsMissing_StoresNothing()
    {
        var track = new EmbeddedSubtitle { CodecName = "ass" };

        SubtitleDialogueMeter.Record(track, Dialogue(100), "/missing/video.mkv");

        Assert.Null(track.EntryCount);
        Assert.Null(track.MeasuredMediaFingerprint);
    }

    private static List<SubtitleItem> Dialogue(int count) =>
        Enumerable.Range(0, count)
            .Select(index => Item($"This is spoken line {index}", index * (EpisodeMilliseconds / count)))
            .ToList();

    private static IEnumerable<SubtitleItem> Karaoke(int count)
    {
        string[] syllables = ["ka", "ze", "no", "u", "ta", "mi", "ra", "i"];
        return Enumerable.Range(0, count).Select(index => Item(syllables[index % syllables.Length], index * 10));
    }

    private static SubtitleItem Item(string text, int start) => new()
    {
        StartTime = start,
        EndTime = start + 900,
        Lines = [text],
        PlaintextLines = [text]
    };
}
