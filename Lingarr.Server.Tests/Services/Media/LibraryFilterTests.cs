using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lingarr.Core.Configuration;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Interfaces.Services.Integration;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Interfaces.Services.Sync;
using Lingarr.Server.Models.Api;
using Lingarr.Server.Services;
using Lingarr.Server.Services.Media;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace Lingarr.Server.Tests.Services.Media;

public class LibraryFilterTests
{
    private static readonly TranslationState[] AllStates = Enum.GetValues<TranslationState>();

    [Fact]
    public void FilterGroups_NeverShareAState()
    {
        var groups = new[]
        {
            LibraryFilter.Translated,
            LibraryFilter.ToTranslate,
            LibraryFilter.WaitingForSource,
            LibraryFilter.NeedsAttention
        };

        var states = groups.SelectMany(group => LibraryFilters.StatesOf(group)).ToList();

        Assert.Equal(states.Count, states.Distinct().Count());
    }

    [Fact]
    public void FilterGroups_CoverTheBlockedMediaStates()
    {
        var blocked = new[]
        {
            TranslationState.OcrBlocked,
            TranslationState.Failed,
            TranslationState.Stale,
            TranslationState.AwaitingSource
        };

        var covered = LibraryFilters.StatesOf(LibraryFilter.NeedsAttention)
            .Concat(LibraryFilters.StatesOf(LibraryFilter.WaitingForSource));

        Assert.Equal(blocked.OrderBy(state => state), covered.OrderBy(state => state));
    }

    [Fact]
    public async Task GetMovies_ForAGroup_ListsOnlyMoviesInThatGroup()
    {
        await using var context = BuildContext();
        AddMovies(context, TranslationState.Complete, TranslationState.Complete, TranslationState.Failed,
            TranslationState.OcrBlocked, TranslationState.AwaitingSource, TranslationState.Pending);
        await context.SaveChangesAsync();

        var page = await BuildService(context).GetMovies(null, "Title", true, 1, 50, LibraryFilter.NeedsAttention);

        Assert.Equal(2, page.TotalCount);
        Assert.All(page.Items, movie => Assert.Contains(
            (TranslationState)movie.TranslationState,
            new[] { TranslationState.Failed, TranslationState.OcrBlocked }));
    }

    [Fact]
    public async Task GetMovies_ForExcluded_ListsExcludedMoviesWhateverTheirState()
    {
        await using var context = BuildContext();
        AddMovies(context, TranslationState.Complete, TranslationState.Pending);
        await context.SaveChangesAsync();
        context.Movies.First(movie => movie.TranslationState == TranslationState.Complete)
            .ExcludeFromTranslation = true;
        await context.SaveChangesAsync();

        var page = await BuildService(context).GetMovies(null, "Title", true, 1, 50, LibraryFilter.Excluded);

        var movie = Assert.Single(page.Items);
        Assert.True(movie.ExcludeFromTranslation);
    }

    [Fact]
    public async Task GetMovieCounts_CountsEveryGroupFromTheSameRows()
    {
        await using var context = BuildContext();
        AddMovies(context,
            TranslationState.Complete, TranslationState.Complete, TranslationState.Complete,
            TranslationState.Pending, TranslationState.InProgress,
            TranslationState.AwaitingSource, TranslationState.AwaitingSource,
            TranslationState.Failed, TranslationState.Stale,
            TranslationState.NotApplicable);
        await context.SaveChangesAsync();
        context.Movies.First(movie => movie.TranslationState == TranslationState.Pending)
            .ExcludeFromTranslation = true;
        await context.SaveChangesAsync();

        var counts = await BuildService(context).GetMovieCounts();

        Assert.Equal(10, counts.All);
        Assert.Equal(3, counts.Translated);
        Assert.Equal(2, counts.ToTranslate);
        Assert.Equal(2, counts.WaitingForSource);
        Assert.Equal(2, counts.NeedsAttention);
        Assert.Equal(1, counts.Excluded);
    }

    [Fact]
    public async Task GetMovieCounts_AgreesWithTheListOfEachGroup()
    {
        await using var context = BuildContext();
        AddMovies(context, AllStates.Concat(AllStates).ToArray());
        await context.SaveChangesAsync();
        var service = BuildService(context);

        var counts = await service.GetMovieCounts();

        Assert.Equal(counts.Translated, (await service.GetMovies(null, null, true, 1, 100, LibraryFilter.Translated)).TotalCount);
        Assert.Equal(counts.ToTranslate, (await service.GetMovies(null, null, true, 1, 100, LibraryFilter.ToTranslate)).TotalCount);
        Assert.Equal(counts.WaitingForSource, (await service.GetMovies(null, null, true, 1, 100, LibraryFilter.WaitingForSource)).TotalCount);
        Assert.Equal(counts.NeedsAttention, (await service.GetMovies(null, null, true, 1, 100, LibraryFilter.NeedsAttention)).TotalCount);
        Assert.Equal(counts.All, (await service.GetMovies(null, null, true, 1, 100)).TotalCount);
    }

    [Fact]
    public async Task StateGroups_LeaveOutMissingMovies_ButAllKeepsThem()
    {
        await using var context = BuildContext();
        AddMovies(context, TranslationState.Failed, TranslationState.Failed, TranslationState.Complete);
        await context.SaveChangesAsync();
        context.Movies.First(movie => movie.TranslationState == TranslationState.Failed).MissingSince =
            DateTime.UtcNow;
        await context.SaveChangesAsync();
        var service = BuildService(context);

        var counts = await service.GetMovieCounts();
        var failed = await service.GetMovies(null, null, true, 1, 50, LibraryFilter.NeedsAttention);

        Assert.Equal(3, counts.All);
        Assert.Equal(1, counts.NeedsAttention);
        Assert.Equal(1, failed.TotalCount);
        Assert.Equal(3, (await service.GetMovies(null, null, true, 1, 50)).TotalCount);
    }

    [Fact]
    public async Task GetMovieCounts_AgreeWithBlockedMedia()
    {
        await using var context = BuildContext();
        AddMovies(context,
            TranslationState.Failed, TranslationState.Failed, TranslationState.OcrBlocked,
            TranslationState.Stale, TranslationState.AwaitingSource, TranslationState.AwaitingSource,
            TranslationState.AwaitingSource, TranslationState.Complete);
        await context.SaveChangesAsync();
        // One of each kind is gone from Radarr: neither page may count it.
        foreach (var state in new[] { TranslationState.Failed, TranslationState.AwaitingSource })
        {
            context.Movies.First(movie => movie.TranslationState == state).MissingSince = DateTime.UtcNow;
        }
        await context.SaveChangesAsync();

        var counts = await BuildService(context).GetMovieCounts();
        var blocked = await BuildBlockedMediaService(context).GetBlockedMediaAsync();

        var blockedCount = (TranslationState state) => blocked.CountsByState.GetValueOrDefault(state.ToString());
        Assert.Equal(
            blockedCount(TranslationState.Failed) + blockedCount(TranslationState.OcrBlocked) +
            blockedCount(TranslationState.Stale),
            counts.NeedsAttention);
        Assert.Equal(blockedCount(TranslationState.AwaitingSource), counts.WaitingForSource);
    }

    private static void AddMovies(LingarrDbContext context, params TranslationState[] states)
    {
        for (var index = 0; index < states.Length; index++)
        {
            context.Movies.Add(new Movie
            {
                RadarrId = index + 1,
                Title = $"Movie {index:00}",
                FileName = $"movie-{index}.mkv",
                Path = $"/media/movie-{index}",
                DateAdded = DateTime.UtcNow,
                TranslationState = states[index]
            });
        }
    }

    private static LingarrDbContext BuildContext()
    {
        var options = new DbContextOptionsBuilder<LingarrDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new LingarrDbContext(options);
    }

    private static BlockedMediaService BuildBlockedMediaService(LingarrDbContext context)
    {
        var settings = new Mock<ISettingService>();
        settings
            .Setup(service => service.GetSetting(SettingKeys.SubtitleExtraction.OcrMinQualityScore))
            .ReturnsAsync("80");
        return new BlockedMediaService(context, settings.Object, Mock.Of<IMediaStateService>());
    }

    private static MediaService BuildService(LingarrDbContext context)
    {
        var subtitles = new Mock<ISubtitleService>();
        subtitles
            .Setup(service => service.GetAllSubtitles(It.IsAny<string>()))
            .ReturnsAsync(new List<Lingarr.Server.Models.FileSystem.Subtitles>());

        return new MediaService(
            context,
            subtitles.Object,
            Mock.Of<ISonarrService>(),
            Mock.Of<IShowSyncService>(),
            Mock.Of<IRadarrService>(),
            Mock.Of<IMovieSyncService>(),
            Mock.Of<IMediaSubtitleProcessor>(),
            Mock.Of<IInstanceConfigService>(),
            NullLogger<MediaService>.Instance);
    }
}
