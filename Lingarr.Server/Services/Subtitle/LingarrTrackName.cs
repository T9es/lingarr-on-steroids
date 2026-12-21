namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// The title of a subtitle track that Lingarr adds to a video: "pl (Lingarr)" for the dialogue and
/// "pl signs (Lingarr)" for a signs or forced track.
/// </summary>
internal static class LingarrTrackName
{
    private const string Marker = "(Lingarr)";

    public static string Create(string language, string? supplementalCaption) =>
        string.IsNullOrWhiteSpace(supplementalCaption)
            ? $"{language} {Marker}"
            : $"{language} {supplementalCaption} {Marker}";

    public static bool IsLingarrTrack(string? title) =>
        title?.Contains(Marker, StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// What the track holds besides dialogue ("signs", "forced"), or an empty string for dialogue.
    /// </summary>
    public static string GetSupplementalCaption(string? title)
    {
        var markerIndex = title?.IndexOf(Marker, StringComparison.OrdinalIgnoreCase) ?? -1;
        if (markerIndex < 0)
        {
            return string.Empty;
        }

        var words = title![..markerIndex].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Skip(1)).ToLowerInvariant();
    }

    public static bool IsSupplemental(string? title) => GetSupplementalCaption(title).Length > 0;
}
