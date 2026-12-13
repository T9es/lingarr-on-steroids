namespace Lingarr.Server.Exceptions;

/// <summary>
/// Thrown when graduated chunk splitting still leaves lines untranslated. Carries the lines the
/// splitter did translate before giving up, so a caller can keep them instead of paying the
/// provider for them again.
/// </summary>
public class BatchFallbackExhaustedException : TranslationException
{
    /// <summary>
    /// Initializes a new instance of the <see cref="BatchFallbackExhaustedException"/> class.
    /// </summary>
    /// <param name="message">The message that describes the failure.</param>
    /// <param name="translatedBeforeExhaustion">Non-empty translations received before giving up, keyed by position.</param>
    public BatchFallbackExhaustedException(
        string message,
        IReadOnlyDictionary<int, string> translatedBeforeExhaustion)
        : base(message)
    {
        TranslatedBeforeExhaustion = translatedBeforeExhaustion;
    }

    /// <summary>
    /// Non-empty translations, keyed by position, that the splitter received before giving up.
    /// </summary>
    public IReadOnlyDictionary<int, string> TranslatedBeforeExhaustion { get; }
}
