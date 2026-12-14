using System.Text.RegularExpressions;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// The naming rule for the private copy that <see cref="SourceSubtitleResolver"/> extracts an
/// embedded track into before translating it: the cache entry's file name plus
/// <c>.prepare-{guid}</c>, in the same folder and with the same extension.
/// </summary>
internal static class PreparedSubtitleCopy
{
    /// <summary>
    /// Separates the cache entry's name from the copy's random id.
    /// </summary>
    public const string Marker = ".prepare-";

    private static readonly Regex CopyId = new(
        Regex.Escape(Marker) + @"[0-9a-f]{32}(?=\.[^.\\/]*\z)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// A path for a new copy of the cache entry, with a fresh random id.
    /// </summary>
    public static string CreatePath(string cacheEntryPath)
    {
        return Path.Combine(
            Path.GetDirectoryName(cacheEntryPath)!,
            $"{Path.GetFileNameWithoutExtension(cacheEntryPath)}{Marker}{Guid.NewGuid():N}{Path.GetExtension(cacheEntryPath)}");
    }

    /// <summary>
    /// The path of the cache entry a copy was made from, found by removing the copy's id from the
    /// file name. Any other path comes back unchanged.
    /// </summary>
    public static string ToCacheEntryPath(string path)
    {
        return CopyId.Replace(path, string.Empty);
    }
}
