using System.Linq;
using Lingarr.Server.Services.Subtitle;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public class SubtitleLanguageDetectionServiceTests
{
    [Fact]
    public void SelectProviderSample_PrefersSentencesOverDrawingsAndKaraoke()
    {
        var karaoke = Enumerable.Repeat(new[] { "ka", "ze", "no", "m 0 0 l 100 0 100 50 0 50" }, 500).SelectMany(line => line);
        var dialogue = Enumerable.Range(1, 40).Select(index => $"We will meet again on day {index}.");

        var sample = SubtitleLanguageDetectionService.SelectProviderSample(karaoke.Concat(dialogue));

        Assert.Equal(12, sample.Count);
        Assert.All(sample, line => Assert.StartsWith("We will meet again", line));
        Assert.Equal(sample.Count, sample.Distinct().Count());
    }

    [Fact]
    public void SelectProviderSample_KeepsShortLinesWhenThereIsNothingElse()
    {
        Assert.Equal(
            ["Entrance", "No smoking"],
            SubtitleLanguageDetectionService.SelectProviderSample(["Entrance", "No smoking", "Entrance", "123"]));
    }

    [Fact]
    public void SelectProviderSample_HandlesTextWithoutSpaces()
    {
        Assert.Equal(["明日また会いましょう"], SubtitleLanguageDetectionService.SelectProviderSample(["明日また会いましょう"]));
    }

    [Fact]
    public void SelectProviderSample_ShortensLongLines()
    {
        var line = string.Join(' ', Enumerable.Repeat("word", 1_000));

        Assert.Equal(200, Assert.Single(SubtitleLanguageDetectionService.SelectProviderSample([line])).Length);
    }
}
