namespace Lingarr.Server.Services.Translation;

/// <summary>
/// Finds words that mix Latin and Cyrillic letters, such as "Dziекuję". Models sometimes slip into
/// the other alphabet inside a word. The result looks right at a glance but is not a real word.
/// </summary>
public static class MixedAlphabetText
{
    /// <summary>
    /// Whether the translation has a mixed word that the source does not have itself.
    /// </summary>
    public static bool IsIntroducedBy(string source, string translation)
    {
        var mixedInTranslation = FindMixedWords(translation);
        return mixedInTranslation.Count > 0 && !mixedInTranslation.IsSubsetOf(FindMixedWords(source));
    }

    private static HashSet<string> FindMixedWords(string text)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var start = 0;
        while (start < text.Length)
        {
            if (!char.IsLetter(text[start]))
            {
                start++;
                continue;
            }

            var end = start;
            while (end < text.Length && char.IsLetter(text[end]))
            {
                end++;
            }

            var word = text[start..end];
            if (word.Any(IsLatin) && word.Any(IsCyrillic))
            {
                words.Add(word);
            }

            start = end;
        }

        return words;
    }

    private static bool IsLatin(char letter) =>
        letter is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '\u00C0' and <= '\u024F';

    private static bool IsCyrillic(char letter) => letter is >= '\u0400' and <= '\u052F';
}
