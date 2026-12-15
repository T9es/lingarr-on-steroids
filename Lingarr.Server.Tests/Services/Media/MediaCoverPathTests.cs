using Lingarr.Server.Services.Media;
using Xunit;

namespace Lingarr.Server.Tests.Services.Media;

public class MediaCoverPathTests
{
    [Theory]
    [InlineData("/MediaCover/783/poster.jpg", "MediaCover/783/poster.jpg")]
    [InlineData("MediaCover/783/poster.jpg", "MediaCover/783/poster.jpg")]
    [InlineData("mediacover/12/fanart-1280.jpg", "MediaCover/12/fanart-1280.jpg")]
    [InlineData("/api/v3/MediaCover/5/clearlogo.png", "MediaCover/5/clearlogo.png")]
    public void TryParse_FileUnderMediaCover_ReturnsThePathFromMediaCover(string path, string expected)
    {
        Assert.True(MediaCoverPath.TryParse(path, out var mediaCoverPath));
        Assert.Equal(expected, mediaCoverPath);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("poster.jpg")]
    [InlineData("MediaCover")]
    [InlineData("MediaCover/poster.jpg")]
    [InlineData("MediaCover/../system/status")]
    [InlineData("MediaCover/1/../../system/status")]
    [InlineData("MediaCover/./1/poster.jpg")]
    [InlineData("MediaCover//poster.jpg")]
    [InlineData("MediaCover/1/poster.jpg?apikey=other")]
    [InlineData("MediaCover/1/poster.jpg#x")]
    [InlineData("MediaCover/1/a b.jpg")]
    [InlineData("MediaCover/1/%2e%2e")]
    [InlineData("MediaCover/1\\poster.jpg")]
    [InlineData("MediaCoverX/1/poster.jpg")]
    public void TryParse_AnythingElse_IsRefused(string? path)
    {
        Assert.False(MediaCoverPath.TryParse(path, out var mediaCoverPath));
        Assert.Equal(string.Empty, mediaCoverPath);
    }

    [Theory]
    [InlineData("MediaCover/783/poster.jpg", 250, "MediaCover/783/poster-250.jpg")]
    [InlineData("MediaCover/783/poster.png", 500, "MediaCover/783/poster-500.png")]
    public void ResizedPoster_ForPosterAndKnownWidth_NamesTheSmallerCopy(string path, int width, string expected)
    {
        Assert.Equal(expected, MediaCoverPath.ResizedPoster(path, width));
    }

    [Theory]
    [InlineData("MediaCover/783/poster.jpg", 300)]
    [InlineData("MediaCover/783/poster.jpg", 0)]
    [InlineData("MediaCover/783/fanart.jpg", 250)]
    [InlineData("MediaCover/783/poster-250.jpg", 250)]
    [InlineData("MediaCover/783/poster", 250)]
    public void ResizedPoster_ForAnythingElse_HasNoSmallerCopy(string path, int width)
    {
        Assert.Null(MediaCoverPath.ResizedPoster(path, width));
    }
}
