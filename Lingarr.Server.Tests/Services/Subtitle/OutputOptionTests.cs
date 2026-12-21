using System.Collections.Generic;
using System.Linq;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Models.FileSystem;
using Lingarr.Server.Services;
using Lingarr.Server.Services.Subtitle;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

/// <summary>The rules behind the options for output files and embedded tracks.</summary>
public class OutputOptionTests
{
    [Theory]
    [InlineData("mitsuketa yo hajimaru sora wo", true)]
    [InlineData("kokoro no naka heart dake", true)]
    [InlineData("motto motto zutto aruite", true)]
    [InlineData("They walked home before the rain started", false)]
    [InlineData("I made a tomato sauce", false)]
    [InlineData("No one told me so", false)]
    [InlineData("Go home to Naomi", false)]
    [InlineData("Sayonara", false)]
    public void IsLikelyRomaji_RecognisesJapaneseInLatinLetters(string text, bool expected)
    {
        Assert.Equal(expected, RomajiText.IsLikelyRomaji(text));
    }

    [Fact]
    public void SimpleStyling_KeepsItalicsAndDropsOtherMarkup()
    {
        Assert.Equal("<i>Far away.</i>", SimpleStyling.Keep("{\\an8}<font size=\"20\"><i>Far away.</i></font>"));
    }

    [Theory]
    [InlineData(true, new[] { "Polish", "pl (Lingarr)" })]
    [InlineData(false, new[] { "pl (Lingarr)" })]
    public void SelectTargetCandidates_AlwaysCountsTheDialogueLingarrAdded(bool skipWhenEmbedded, string[] expected)
    {
        var tracks = new[] { "Polish", "pl (Lingarr)", "pl signs (Lingarr)" }
            .Select(title => new EmbeddedSubtitle { CodecName = "subrip", Language = "pl", Title = title, IsTextBased = true })
            .ToList();

        Assert.Equal(
            expected,
            EmbeddedTargetSubtitleHelper.SelectTargetCandidates(tracks, skipWhenEmbedded).Select(track => track.Title));
    }

    [Fact]
    public void FindLingarrTrackIdsToReplace_KeepsSignsAndDialogueApart()
    {
        const string tracks = """
            {"tracks":[
              {"id":2,"type":"subtitles","codec":"SubRip/SRT","properties":{"language":"pol","track_name":"pl (Lingarr)","codec_id":"S_TEXT/UTF8"}},
              {"id":3,"type":"subtitles","codec":"SubRip/SRT","properties":{"language":"pol","track_name":"pl signs (Lingarr)","codec_id":"S_TEXT/UTF8"}}]}
            """;

        Assert.Equal([2], MkvEmbeddingService.FindLingarrTrackIdsToReplace(tracks, "pl", ".srt", "pl (Lingarr)"));
        Assert.Equal([3], MkvEmbeddingService.FindLingarrTrackIdsToReplace(tracks, "pl", ".srt", "pl signs (Lingarr)"));
    }

    [Fact]
    public void FilterMatchingSubtitles_KnowsTheLanguageOfAFileWhoseNameLeavesItOut()
    {
        var languages = MediaSubtitleMatcher.ExtractGeneratedLanguages(
        [
            new TranslationRequest
            {
                Title = "Example",
                SourceLanguage = "en",
                TargetLanguage = "pl",
                MediaType = MediaType.Movie,
                Status = TranslationStatus.Completed,
                GeneratedSubtitlePaths = """["/media/Example.-ai-.srt"]"""
            }
        ]);

        var matching = MediaSubtitleMatcher.FilterMatchingSubtitles(
            "Example",
            [
                new Subtitles { Path = "/media/Example.-ai-.srt", FileName = "Example.-ai-" },
                new Subtitles { Path = "/media/Example.srt", FileName = "Example" }
            ],
            languages);

        Assert.Equal(["pl", ""], matching.Select(subtitle => subtitle.Language));
    }

    [Fact]
    public void FixOverlappingSubtitles_NeverEndsALineBeforeItStarts()
    {
        var service = new SubtitleService(NullLogger<SubtitleService>.Instance);
        var subtitles = Enumerable.Range(0, 4)
            .Select(index => new SubtitleItem
            {
                Position = index + 1,
                StartTime = index < 2 ? 10_000 : 10_000 + index * 2_000,
                EndTime = 11_500 + (index < 2 ? 0 : index * 2_000),
                Lines = ["Three short words"]
            })
            .ToList();

        var result = service.FixOverlappingSubtitles(subtitles);

        Assert.All(result, subtitle => Assert.True(subtitle.EndTime > subtitle.StartTime));
    }
}
