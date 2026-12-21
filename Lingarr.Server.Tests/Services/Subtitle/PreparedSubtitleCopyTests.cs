using System.IO;
using Lingarr.Server.Services.Subtitle;
using Xunit;

namespace Lingarr.Server.Tests.Services.Subtitle;

public class PreparedSubtitleCopyTests
{
    [Fact]
    public void CreatePath_NamesANewCopyThatLeadsBackToItsCacheEntry()
    {
        var cacheEntry = Path.Combine(Path.GetTempPath(), "embedded-subtitle-cache", "movie-7-stream-0-en.srt");

        var firstCopy = PreparedSubtitleCopy.CreatePath(cacheEntry);
        var secondCopy = PreparedSubtitleCopy.CreatePath(cacheEntry);

        Assert.NotEqual(firstCopy, secondCopy);
        Assert.Equal(Path.GetDirectoryName(cacheEntry), Path.GetDirectoryName(firstCopy));
        Assert.Equal(".srt", Path.GetExtension(firstCopy));
        Assert.Equal(cacheEntry, PreparedSubtitleCopy.ToCacheEntryPath(firstCopy));
        Assert.Equal(cacheEntry, PreparedSubtitleCopy.ToCacheEntryPath(secondCopy));
    }

    [Theory]
    [InlineData("/media/filmy/Movie/Movie.en.srt")]
    [InlineData("/cache/movie-7-stream-0-en.prepare-notacopyid.srt")]
    [InlineData("/cache/movie-7-stream-0-en.prepare-0123456789abcdef0123456789abcdef.old.srt")]
    public void ToCacheEntryPath_LeavesOtherPathsUnchanged(string path)
    {
        Assert.Equal(path, PreparedSubtitleCopy.ToCacheEntryPath(path));
    }
}
