using Lingarr.Core.Data;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Models.Api;
using Microsoft.EntityFrameworkCore;

namespace Lingarr.Server.Services;

/// <inheritdoc />
public class MediaAccessService : IMediaAccessService
{
    // Enough to notice a wrong mount without walking a whole library.
    private const int FolderSample = 200;

    private readonly LingarrDbContext _dbContext;

    public MediaAccessService(LingarrDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    /// <inheritdoc />
    public async Task<MediaAccessResult> CheckAsync(CancellationToken cancellationToken)
    {
        var movies = await _dbContext.Movies
            .Where(movie => movie.MissingSince == null)
            .Select(movie => movie.Path)
            .ToListAsync(cancellationToken);
        var episodes = await _dbContext.Episodes
            .Where(episode => episode.MissingSince == null)
            .Select(episode => episode.Path)
            .ToListAsync(cancellationToken);

        return new MediaAccessResult(Summarize(movies), Summarize(episodes));
    }

    private static MediaAccessSummary Summarize(List<string?> paths)
    {
        var folders = paths
            .OfType<string>()
            .Where(path => path.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Take(FolderSample)
            .ToList();
        var unreadable = folders.Where(folder => !CanRead(folder)).ToList();
        var readable = folders.Except(unreadable).FirstOrDefault();

        return new MediaAccessSummary(
            paths.Count,
            folders.Count,
            unreadable.Count,
            unreadable.FirstOrDefault(),
            readable == null ? null : CanWrite(readable));
    }

    private static bool CanRead(string folder)
    {
        try
        {
            using var entries = Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
            entries.MoveNext();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // Subtitles are saved next to the video, so reading alone is not enough.
    private static bool CanWrite(string folder)
    {
        try
        {
            using var probe = new FileStream(
                Path.Combine(folder, $".lingarr-write-check-{Guid.NewGuid():N}"),
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: 1,
                FileOptions.DeleteOnClose);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
