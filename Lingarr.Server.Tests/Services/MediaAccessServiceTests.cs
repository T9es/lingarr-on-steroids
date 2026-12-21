using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Server.Services;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Lingarr.Server.Tests.Services;

public sealed class MediaAccessServiceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("media-access-").FullName;
    private readonly LingarrDbContext _context = new(new DbContextOptionsBuilder<LingarrDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);

    public void Dispose()
    {
        _context.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task CheckAsync_ReportsUnreadableFoldersAndLeavesNoFileBehind()
    {
        var mounted = Directory.CreateDirectory(Path.Combine(_root, "mounted")).FullName;
        var absent = Path.Combine(_root, "absent");
        AddMovie(1, mounted);
        AddMovie(2, absent);
        AddMovie(3, Path.Combine(_root, "removed-from-radarr"), DateTime.UtcNow);
        await _context.SaveChangesAsync();

        var result = await new MediaAccessService(_context).CheckAsync(CancellationToken.None);

        Assert.Equal(2, result.Movies.Items);
        Assert.Equal(2, result.Movies.CheckedFolders);
        Assert.Equal(1, result.Movies.UnreadableFolders);
        Assert.Equal(absent, result.Movies.UnreadableExample);
        Assert.True(result.Movies.CanWrite);
        Assert.Empty(Directory.GetFiles(mounted));
        Assert.Equal(0, result.Episodes.Items);
        Assert.Null(result.Episodes.CanWrite);
    }

    private void AddMovie(int id, string path, DateTime? missingSince = null) =>
        _context.Movies.Add(new Movie
        {
            RadarrId = id,
            Title = $"Movie {id}",
            FileName = $"movie-{id}",
            Path = path,
            DateAdded = DateTime.UtcNow,
            MissingSince = missingSince
        });
}
