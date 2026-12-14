using Lingarr.Server.Models.CustomSources;

namespace Lingarr.Server.Interfaces.Services;

public interface ICustomSourceScannerService
{
    /// <summary>
    /// Indexes the videos of one folder source and updates their translation status.
    /// </summary>
    /// <param name="evaluateAll">Re-check every item, not only the new or undecided ones.</param>
    Task<CustomSourceScanResult> ScanSourceAsync(
        int customSourceId,
        CancellationToken cancellationToken = default,
        bool evaluateAll = false);
}
