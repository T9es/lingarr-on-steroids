using System.Text.RegularExpressions;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// Recognises Japanese written in Latin letters, as anime subtitles do for song lyrics.
/// </summary>
internal static partial class RomajiText
{
    private const int MinimumWords = 3;
    private const int MinimumSyllables = 6;

    /// <summary>English words that could be read as Japanese syllables but do not occur in romaji.</summary>
    private static readonly HashSet<string> EnglishWords =
    [
        "a", "i", "he", "we", "she", "go", "home", "my", "one", "some", "come", "same", "more",
        "make", "nice", "like", "use", "mine", "here", "there", "tomato", "potato"
    ];

    /// <summary>
    /// Whether the line reads as romanised Japanese. One other word is allowed, because lyrics mix in
    /// English ("Hoshi no wa heart dake"). Only meaningful for text that is otherwise English: other
    /// languages, such as Italian, build words from the same syllables.
    /// </summary>
    public static bool IsLikelyRomaji(string text)
    {
        var words = WordRegex().Matches(text).Select(match => match.Value.ToLowerInvariant()).ToList();
        var syllableCounts = words
            .Select(word => SyllablesRegex().Match(word))
            .Where(match => match.Success)
            .Select(match => match.Groups["syllable"].Captures.Count)
            .ToList();

        return words.Count >= MinimumWords &&
               !words.Any(EnglishWords.Contains) &&
               words.Count - syllableCounts.Count <= 1 &&
               syllableCounts.Sum() >= MinimumSyllables &&
               syllableCounts.Max() >= 3;
    }

    [GeneratedRegex(@"\p{L}+")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"^(?:(?<syllable>(?:kk|ss|tt|pp|tc|k|g|s|z|t|d|n|h|b|p|m|r|w|f|j|y|ky|gy|ny|hy|by|py|my|ry|sh|ssh|ch|cch|ts|tts|jj)?[aiueo])|(?<syllable>n(?![aiueoy])))+$")]
    private static partial Regex SyllablesRegex();
}
