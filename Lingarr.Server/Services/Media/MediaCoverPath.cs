using System.Text.RegularExpressions;

namespace Lingarr.Server.Services.Media;

/// <summary>
/// The only kind of path the image proxy forwards to Radarr or Sonarr: a file under
/// <c>MediaCover</c>. The proxy adds the instance's API key to every request it makes, so it must
/// never be a way to reach another endpoint.
/// </summary>
public static partial class MediaCoverPath
{
    private const string Root = "MediaCover";

    // Radarr and Sonarr resize posters to these widths when they refresh a title.
    private static readonly int[] PosterWidths = [250, 500];

    [GeneratedRegex(@"^[A-Za-z0-9_\-]+(\.[A-Za-z0-9_\-]+)*$")]
    private static partial Regex SegmentPattern();

    /// <summary>
    /// Reads the part of <paramref name="path"/> that starts at <c>MediaCover</c>, e.g.
    /// <c>/MediaCover/12/poster.jpg</c> becomes <c>MediaCover/12/poster.jpg</c>.
    /// </summary>
    /// <returns>False when the path is not a file under MediaCover.</returns>
    public static bool TryParse(string? path, out string mediaCoverPath)
    {
        mediaCoverPath = string.Empty;
        if (string.IsNullOrEmpty(path))
        {
            return false;
        }

        var start = path.IndexOf(Root, StringComparison.OrdinalIgnoreCase);
        if (start < 0)
        {
            return false;
        }

        var segments = path[start..].Split('/');
        if (!segments[0].Equals(Root, StringComparison.OrdinalIgnoreCase)
            || segments.Length < 3
            || !segments.All(SegmentPattern().IsMatch))
        {
            return false;
        }

        segments[0] = Root;
        mediaCoverPath = string.Join('/', segments);
        return true;
    }

    /// <summary>
    /// The smaller copy of a poster, e.g. <c>MediaCover/12/poster.jpg</c> at 250 wide becomes
    /// <c>MediaCover/12/poster-250.jpg</c>.
    /// </summary>
    /// <returns>Null when the file is not a poster or the width is not one that is made.</returns>
    public static string? ResizedPoster(string mediaCoverPath, int width)
    {
        if (!PosterWidths.Contains(width))
        {
            return null;
        }

        var slash = mediaCoverPath.LastIndexOf('/');
        var fileName = mediaCoverPath[(slash + 1)..];
        var dot = fileName.LastIndexOf('.');
        if (dot < 0 || fileName[..dot] != "poster")
        {
            return null;
        }

        return $"{mediaCoverPath[..(slash + 1)]}poster-{width}{fileName[dot..]}";
    }
}
