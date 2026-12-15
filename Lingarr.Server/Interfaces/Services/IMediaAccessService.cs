using Lingarr.Server.Models.Api;

namespace Lingarr.Server.Interfaces.Services;

/// <summary>Checks that synced media can be reached on disk.</summary>
public interface IMediaAccessService
{
    /// <summary>Opens the folders recorded by the last sync and tries to write to one.</summary>
    Task<MediaAccessResult> CheckAsync(CancellationToken cancellationToken);
}
