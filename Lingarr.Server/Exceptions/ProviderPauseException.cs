namespace Lingarr.Server.Exceptions;

public class ProviderPauseException : TranslationException
{
    public ProviderPauseException(
        string provider,
        string reason,
        DateTime? resumeAt = null,
        Exception? exception = null)
        : base(reason, exception)
    {
        Provider = provider;
        Reason = reason;
        ResumeAt = resumeAt;
    }

    public string Provider { get; }
    public string Reason { get; }
    public DateTime? ResumeAt { get; }

    /// <summary>
    /// True when <see cref="ResumeAt"/> is an exact, known moment (for example a daily limit resetting)
    /// rather than a guess at when a flaky provider will recover. A fixed time is honoured as given:
    /// no escalating back-off, and the pause does not count as a retry.
    /// </summary>
    public virtual bool HasFixedResumeTime => false;
}
