using Lingarr.Server.Services.Subtitle;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public class PlainTextSubtitleOutputRendererTests
{
    [Theory]
    [InlineData("WWWWWWW")]
    [InlineData("1234567")]
    public void ShouldSkipSubtitle_SkipsSingleTokenVisualDebris(string text)
    {
        var lines = PlainTextSubtitleOutputRenderer.ConvertToPlainTextLines(text);

        Assert.True(PlainTextSubtitleOutputRenderer.ShouldSkipSubtitle(lines));
    }

    [Theory]
    [InlineData("Unison")]
    [InlineData("PRESENTS")]
    public void ShouldSkipSubtitle_KeepsWordLikeCredits(string text)
    {
        var lines = PlainTextSubtitleOutputRenderer.ConvertToPlainTextLines(text);

        Assert.False(PlainTextSubtitleOutputRenderer.ShouldSkipSubtitle(lines));
    }

    [Theory]
    [InlineData(@"{\p1}m 0 0 l 10 0 10 10{\p0}")]
    [InlineData(@"{\an7\p1}m 49.992 0 b 21.997 0 0 13.86 0 31.5 0 49.14 21.997 63 49.992 63 77.988 63 99.984 49.14 99.984 31.5 99.984 13.86 77.988 0 49.992 0")]
    [InlineData(@"{\pos(10,20)\p4\c&HFFFFFF&}m 0 0 l 10 0\N10 10 l 0 10")]
    [InlineData("m 49.992 0 b 21.997 0 0 13.86 0 31.5 0 49.14 21.997 63 49.992 63 77.988 63 99.984 49.14 49.992 0")]
    public void ShouldSkipSubtitle_SkipsDrawings(string text)
    {
        var lines = PlainTextSubtitleOutputRenderer.ConvertToPlainTextLines(text);

        Assert.True(PlainTextSubtitleOutputRenderer.ShouldSkipSubtitle(lines));
    }

    [Theory]
    [InlineData(@"{\p1}m 15 0 b 26 6 27 20 14 20{\p0}a", "a")]
    [InlineData(@"{\an5\p1}m 15 0 b 26 6 27 20 14 20{\p0\fs30}Sala 12\NPiętro 3", "Sala 12|Piętro 3")]
    [InlineData(@"{\pbo10\pos(5,5)}Zwykły tekst", "Zwykły tekst")]
    [InlineData("M 16 i M 4 to karabiny", "M 16 i M 4 to karabiny")]
    [InlineData("10 20 30", "10 20 30")]
    public void ConvertToPlainTextLines_KeepsTextAroundDrawings(string text, string expected)
    {
        Assert.Equal(expected.Split('|'), PlainTextSubtitleOutputRenderer.ConvertToPlainTextLines(text));
    }

    [Fact]
    public void ShouldSkipSubtitle_KeepsTextThatStartsLikeADrawing()
    {
        var lines = PlainTextSubtitleOutputRenderer.ConvertToPlainTextLines("M 16 i M 4 to karabiny");

        Assert.False(PlainTextSubtitleOutputRenderer.ShouldSkipSubtitle(lines));
    }
}
