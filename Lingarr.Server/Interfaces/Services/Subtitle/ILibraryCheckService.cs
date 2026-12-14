using Lingarr.Server.Models;

namespace Lingarr.Server.Interfaces.Services.Subtitle;

/// <summary>
/// Looks for problems in finished translations without changing media, subtitles or queue.
/// </summary>
public interface ILibraryCheckService
{
    /// <summary>Checks every completed movie and episode and stores the result.</summary>
    Task RunAsync(LibraryCheckProgress progress, CancellationToken cancellationToken);

    /// <summary>The last result without ignored findings, or null if no check has finished.</summary>
    Task<LibraryCheckResult?> GetResultAsync(CancellationToken cancellationToken);

    /// <summary>Hides findings, also in later checks.</summary>
    Task IgnoreAsync(IReadOnlyCollection<string> ids);

    /// <summary>Shows all ignored findings again.</summary>
    Task RestoreIgnoredAsync();

    /// <summary>Queues new translations for the chosen findings, at most 50 at a time.</summary>
    Task<LibraryCheckRequeueResult> RequeueAsync(
        IReadOnlyCollection<string> ids,
        CancellationToken cancellationToken);
}
