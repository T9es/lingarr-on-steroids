using System.Globalization;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// Identifies the current content of a media file without hashing it, so facts read from the file
/// (line counts, detected languages) are dropped once the file is replaced.
/// </summary>
internal static class MediaFileFingerprint
{
    /// <summary>Returns null when the file cannot be read.</summary>
    public static string? Create(string? mediaFilePath)
    {
        if (string.IsNullOrWhiteSpace(mediaFilePath))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(mediaFilePath);
            return info.Exists
                ? string.Create(CultureInfo.InvariantCulture, $"{info.Length}:{info.LastWriteTimeUtc.Ticks}")
                : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
