using System.Globalization;

namespace Lingarr.Server.Exceptions;

/// <summary>
/// A provider's daily output token limit is used up. Translation pauses until the limit resets
/// (or until the limit is raised, which resumes paused requests).
/// </summary>
public sealed class TokenLimitReachedException : ProviderPauseException
{
    public TokenLimitReachedException(string provider, long tokensUsed, long tokenLimit, DateTime resetAtUtc)
        : base(provider, BuildReason(tokensUsed, tokenLimit, resetAtUtc), resetAtUtc)
    {
        TokensUsed = tokensUsed;
        TokenLimit = tokenLimit;
    }

    public long TokensUsed { get; }
    public long TokenLimit { get; }

    public override bool HasFixedResumeTime => true;

    private static string BuildReason(long tokensUsed, long tokenLimit, DateTime resetAtUtc)
    {
        var used = tokensUsed.ToString("N0", CultureInfo.InvariantCulture);
        var limit = tokenLimit.ToString("N0", CultureInfo.InvariantCulture);
        return $"Daily output token limit reached ({used} of {limit}). " +
               $"Resumes at {resetAtUtc:yyyy-MM-dd HH:mm} UTC, or sooner if the limit is raised.";
    }
}
