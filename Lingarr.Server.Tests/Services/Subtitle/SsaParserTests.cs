using System.IO;
using System.Text;
using Lingarr.Server.Services.Subtitle;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public class SsaParserTests
{
    [Fact]
    public void ParseStream_ShouldHandleIndentedCaseInsensitiveSections()
    {
        const string content = """
 [script info]
 Title: Example
 WrapStyle: 0

 [v4+ styles]
 Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
 Style: Default,Arial,28,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,2,2,10,10,10,1

 [events]
 format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
 dialogue: 0,0:00:01.00,0:00:03.00,Default,,0,0,0,,Hello\NWorld
 """;

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));

        var subtitles = new SsaParser().ParseStream(stream, Encoding.UTF8);

        var subtitle = Assert.Single(subtitles);
        Assert.Equal(["Hello", "World"], subtitle.Lines);
    }

    [Fact]
    public void ParseStream_ShouldStripUnclosedAndMultilineAssDrawingsFromPlaintextLines()
    {
        var dialogues = new StringBuilder("""
            [Script Info]
            Title: Drawing Health Check
            WrapStyle: 0

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Default,Arial,28,&H00FFFFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,2,2,10,10,10,1

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text

            """);

        for (var i = 0; i < 60; i++)
        {
            dialogues.AppendLine($"Dialogue: 0,0:00:{i:00}.00,0:00:{i:00}.50,Default,,0,0,0,,Line {i + 1} spoken dialogue");
            dialogues.AppendLine($"Dialogue: 0,0:01:{i:00}.00,0:01:{i:00}.50,Default,,0,0,0,,{{\\an7\\bord0\\p1}}m 0 0 l 100 0 b 120 10 130 20\\Nm 10 10 l 20 20");
        }

        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(dialogues.ToString()));

        var subtitles = new SsaParser().ParseStream(stream, Encoding.UTF8);
        var health = SubtitleSourceHealthAnalyzer.Analyze(subtitles);

        Assert.Equal(120, subtitles.Count);
        Assert.All(subtitles[1].PlaintextLines, line => Assert.Equal(string.Empty, line));
        Assert.StartsWith("{\\an7\\bord0\\p1}m 0 0", subtitles[1].Lines[0]);
        Assert.Equal(SubtitleSourceHealthStatus.Healthy, health.Status);
        Assert.Equal(0, health.CorruptEntries);
    }
}
