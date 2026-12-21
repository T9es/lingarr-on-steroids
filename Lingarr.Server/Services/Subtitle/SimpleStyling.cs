using System.Text.RegularExpressions;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>The styling that SRT files can carry and that is worth keeping: italic, bold and underline.</summary>
internal static partial class SimpleStyling
{
    /// <summary>Removes all other markup from a line.</summary>
    public static string Keep(string line) => OtherMarkupRegex().Replace(line, string.Empty).Trim();

    public static bool IsUsedIn(string text) => SimpleTagRegex().IsMatch(text);

    [GeneratedRegex(@"</?[ibu]>", RegexOptions.IgnoreCase)]
    private static partial Regex SimpleTagRegex();

    [GeneratedRegex(@"\{[^}]*\}|<(?!/?[ibu]>)[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex OtherMarkupRegex();
}
