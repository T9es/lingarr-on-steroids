using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Interfaces.Services;
using Lingarr.Server.Models.Api;
using Lingarr.Server.Services.Media;
using Xunit;

namespace Lingarr.Server.Tests.Services.Media;

public class ShowLibraryTests
{
    private const TranslationState Failed = TranslationState.Failed;
    private const TranslationState Pending = TranslationState.Pending;
    private const TranslationState Complete = TranslationState.Complete;
    private const TranslationState Awaiting = TranslationState.AwaitingSource;

    [Fact]
    public void Urgency_ListsTheGroupsInOrder()
    {
        var groups = ShowRollUp.Urgency
            .Select(LibraryFilters.GroupOf)
            .OfType<LibraryFilter>()
            .Select(group => Array.IndexOf(
                new[]
                {
                    LibraryFilter.NeedsAttention, LibraryFilter.ToTranslate,
                    LibraryFilter.WaitingForSource, LibraryFilter.Translated
                },
                group))
            .ToList();

        Assert.Equal(groups.OrderBy(index => index), groups);
        Assert.Equal(Enum.GetValues<TranslationState>().Length, ShowRollUp.Urgency.Count);
    }

    [Fact]
    public void RollUp_TakesTheMostUrgentState()
    {
        var rollUp = ShowRollUp.Of(Enumerable.Repeat(Pending, 20).Append(Failed).Append(Complete));

        Assert.Equal(Failed, rollUp.State);
        Assert.Equal(LibraryFilter.NeedsAttention, rollUp.Group);
        Assert.Equal(22, rollUp.EpisodeCount);
        Assert.Equal(1, rollUp.TranslatedCount);
    }

    [Fact]
    public void RollUp_ShowsWorkInProgressBeforeWorkQueued()
    {
        var rollUp = ShowRollUp.Of([Pending, TranslationState.InProgress, Complete]);

        Assert.Equal(TranslationState.InProgress, rollUp.State);
        Assert.Equal(LibraryFilter.ToTranslate, rollUp.Group);
    }

    [Fact]
    public void RollUp_DoesNotCountExcludedEpisodes()
    {
        var rollUp = ShowRollUp.Of([Complete, TranslationState.NotApplicable, TranslationState.NotApplicable]);

        Assert.Equal(Complete, rollUp.State);
        Assert.Equal(1, rollUp.EpisodeCount);
        Assert.Equal(1, rollUp.TranslatedCount);
    }

    [Fact]
    public void RollUp_OfStatesInNoGroup_IsInNoGroup()
    {
        Assert.Null(ShowRollUp.Of([TranslationState.NoSuitableSubtitles, TranslationState.Unknown]).Group);
        Assert.Null(ShowRollUp.Of([TranslationState.NotApplicable]).Group);
        Assert.Null(ShowRollUp.None.Group);
    }

    [Fact]
    public async Task EveryShowIsInOneGroupAtMost_AndTheCountsAgreeWithTheLists()
    {
        await using var context = LibraryTestSetup.BuildContext();
        AddShow(context, "Done", Complete, Complete);
        AddShow(context, "Mostly done", Complete, Complete, Awaiting);
        AddShow(context, "Working", Complete, Pending);
        AddShow(context, "Broken", Pending, Failed, Complete);
        AddShow(context, "Nothing yet");
        AddShow(context, "Not checked", TranslationState.Unknown);
        await context.SaveChangesAsync();
        var service = LibraryTestSetup.BuildService(context);

        var counts = await service.GetShowCounts();

        Assert.Equal(6, counts.All);
        Assert.Equal(1, counts.Translated);
        Assert.Equal(1, counts.WaitingForSource);
        Assert.Equal(1, counts.ToTranslate);
        Assert.Equal(1, counts.NeedsAttention);
        Assert.Equal(["Done"], await Titles(service, LibraryFilter.Translated));
        Assert.Equal(["Mostly done"], await Titles(service, LibraryFilter.WaitingForSource));
        Assert.Equal(["Working"], await Titles(service, LibraryFilter.ToTranslate));
        Assert.Equal(["Broken"], await Titles(service, LibraryFilter.NeedsAttention));
        Assert.Equal(6, (await service.GetShows(null, null, true, 1, 100)).TotalCount);
    }

    [Fact]
    public async Task EpisodesSonarrReportedMissing_AreLeftOut()
    {
        await using var context = LibraryTestSetup.BuildContext();
        AddShow(context, "Only a missing failure", Complete, Failed);
        await context.SaveChangesAsync();
        context.Episodes.First(episode => episode.TranslationState == Failed).MissingSince = DateTime.UtcNow;
        await context.SaveChangesAsync();
        var service = LibraryTestSetup.BuildService(context);

        var counts = await service.GetShowCounts();
        var show = (await service.GetShows(null, null, true, 1, 10)).Items.Single();

        Assert.Equal(0, counts.NeedsAttention);
        Assert.Equal(1, counts.Translated);
        Assert.Equal(1, show.EpisodeCount);
        Assert.Equal((int)Complete, show.TranslationState);
    }

    [Fact]
    public async Task ExcludedShows_AreCountedAndListedUnderExcluded()
    {
        await using var context = LibraryTestSetup.BuildContext();
        AddShow(context, "Skipped", TranslationState.NotApplicable);
        AddShow(context, "Kept", Complete);
        await context.SaveChangesAsync();
        context.Shows.First(show => show.Title == "Skipped").ExcludeFromTranslation = true;
        await context.SaveChangesAsync();
        var service = LibraryTestSetup.BuildService(context);

        Assert.Equal(1, (await service.GetShowCounts()).Excluded);
        Assert.Equal(["Skipped"], await Titles(service, LibraryFilter.Excluded));
    }

    [Fact]
    public async Task NeedsAttention_ListsTheShowsOfBlockedMediaEpisodes()
    {
        await using var context = LibraryTestSetup.BuildContext();
        AddShow(context, "A", Failed, Failed, Complete);
        AddShow(context, "B", TranslationState.OcrBlocked);
        AddShow(context, "C", TranslationState.Stale, Awaiting);
        AddShow(context, "D", Awaiting, Complete);
        AddShow(context, "E", Failed);
        await context.SaveChangesAsync();
        context.Episodes.First(episode => episode.Season.Show.Title == "E").MissingSince = DateTime.UtcNow;
        await context.SaveChangesAsync();

        var blocked = await LibraryTestSetup.BuildBlockedMediaService(context)
            .GetBlockedMediaAsync(1, 500);
        var needsAttention = LibraryFilters.StatesOf(LibraryFilter.NeedsAttention);
        var episodeIds = blocked.Items
            .Where(item => item.MediaType == "episode" && needsAttention.Contains(item.TranslationState))
            .Select(item => item.MediaId)
            .ToList();
        var blockedShowIds = context.Episodes
            .Where(episode => episodeIds.Contains(episode.Id))
            .Select(episode => episode.Season.ShowId)
            .Distinct()
            .ToList();

        var counts = await LibraryTestSetup.BuildService(context).GetShowCounts();
        var listed = await Titles(LibraryTestSetup.BuildService(context), LibraryFilter.NeedsAttention);

        Assert.Equal(blockedShowIds.Count, counts.NeedsAttention);
        Assert.Equal(["A", "B", "C"], listed);
    }

    [Fact]
    public async Task GetShow_ListsSeasonsInOrder_WithoutMissingEpisodes_AndTheSameRollUpAsTheList()
    {
        await using var context = LibraryTestSetup.BuildContext();
        var show = AddShow(context, "Series", Complete, Pending);
        var later = new Season { SeasonNumber = 2, Show = show, Episodes = [] };
        later.Episodes.Add(NewEpisode(later, 1, Failed, 90));
        later.Episodes.Add(NewEpisode(later, 2, Failed, 91));
        show.Seasons.Insert(0, later);
        await context.SaveChangesAsync();
        context.Episodes.First(episode => episode.SonarrId == 91).MissingSince = DateTime.UtcNow;
        await context.SaveChangesAsync();
        var service = LibraryTestSetup.BuildService(context);

        var detail = await service.GetShow(show.Id);
        var listed = (await service.GetShows(null, null, true, 1, 10)).Items.Single();

        Assert.NotNull(detail);
        Assert.Equal([1, 2], detail.Seasons.Select(season => season.SeasonNumber));
        Assert.Single(detail.Seasons[1].Episodes);
        Assert.Equal(listed.TranslationState, detail.TranslationState);
        Assert.Equal(listed.EpisodeCount, detail.EpisodeCount);
        Assert.Equal(listed.TranslatedCount, detail.TranslatedCount);
    }

    private static async Task<List<string>> Titles(IMediaService service, LibraryFilter filter) =>
        (await service.GetShows(null, "Title", true, 1, 100, filter)).Items.Select(show => show.Title).ToList();

    private static Show AddShow(LingarrDbContext context, string title, params TranslationState[] episodeStates)
    {
        var show = new Show
        {
            SonarrId = context.Shows.Count() + 1,
            Title = title,
            Path = $"/media/{title}",
            DateAdded = DateTime.UtcNow
        };
        var season = new Season { SeasonNumber = 1, Show = show };
        for (var index = 0; index < episodeStates.Length; index++)
        {
            season.Episodes.Add(NewEpisode(season, index + 1, episodeStates[index]));
        }
        show.Seasons.Add(season);
        context.Shows.Add(show);
        return show;
    }

    private static Episode NewEpisode(Season season, int number, TranslationState state, int? sonarrId = null) => new()
    {
        SonarrId = sonarrId ?? season.Show.Seasons.Count * 100 + number,
        EpisodeNumber = number,
        Title = $"Episode {number}",
        Season = season,
        TranslationState = state
    };
}
