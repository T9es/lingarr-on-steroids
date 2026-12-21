using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Models.Api;
using Microsoft.EntityFrameworkCore;

namespace Lingarr.Server.Services.Media;

/// <summary>
/// A show has no state of its own, so it takes the state of its most urgent episode. That puts
/// every show in exactly one library group, and the badge on its row is the one of that group.
/// </summary>
/// <param name="State">The state of the most urgent episode.</param>
/// <param name="EpisodeCount">Episodes that can be translated, which leaves out excluded ones.</param>
/// <param name="TranslatedCount">Episodes that are done.</param>
public readonly record struct ShowRollUp(TranslationState State, int EpisodeCount, int TranslatedCount)
{
    /// <summary>A show without episodes: there is nothing to translate yet.</summary>
    public static readonly ShowRollUp None = new(TranslationState.NotApplicable, 0, 0);

    /// <summary>
    /// From most to least urgent. The groups are in order too (needs attention, to translate,
    /// waiting for a source, translated), so the first state present also decides the group.
    /// The last three are in no group.
    /// </summary>
    public static readonly IReadOnlyList<TranslationState> Urgency =
    [
        TranslationState.Failed,
        TranslationState.OcrBlocked,
        TranslationState.Stale,
        TranslationState.InProgress,
        TranslationState.OcrPending,
        TranslationState.Pending,
        TranslationState.AwaitingSource,
        TranslationState.Complete,
        TranslationState.NoSuitableSubtitles,
        TranslationState.Unknown,
        TranslationState.NotApplicable
    ];

    /// <summary>The library group the show is listed under, if any.</summary>
    public LibraryFilter? Group => LibraryFilters.GroupOf(State);

    /// <summary>
    /// Rolls up episodes that are already in memory.
    /// </summary>
    public static ShowRollUp Of(IEnumerable<TranslationState> episodeStates) =>
        From(episodeStates.GroupBy(state => state).ToDictionary(group => group.Key, group => group.Count()));

    /// <summary>
    /// Rolls the episodes of a show up, from how many of them are in each state.
    /// </summary>
    public static ShowRollUp From(IReadOnlyDictionary<TranslationState, int> episodesByState)
    {
        var state = Urgency.FirstOrDefault(
            candidate => episodesByState.GetValueOrDefault(candidate) > 0,
            TranslationState.NotApplicable);
        var notApplicable = episodesByState.GetValueOrDefault(TranslationState.NotApplicable);

        return new ShowRollUp(
            state,
            episodesByState.Values.Sum() - notApplicable,
            episodesByState.GetValueOrDefault(TranslationState.Complete));
    }
}

public static class ShowRollUps
{
    /// <summary>
    /// Rolls up the episodes of every show with one query, leaving out episodes Sonarr reported
    /// missing, as the Blocked media page does. Shows without episodes are not in the result.
    /// </summary>
    public static async Task<Dictionary<int, ShowRollUp>> RollUpByShowAsync(
        this IQueryable<Episode> episodes)
    {
        var rows = await episodes
            .AsNoTracking()
            .WhereNotMissing()
            .GroupBy(episode => new { episode.Season.ShowId, episode.TranslationState })
            .Select(group => new { group.Key.ShowId, group.Key.TranslationState, Count = group.Count() })
            .ToListAsync();

        return rows
            .GroupBy(row => row.ShowId)
            .ToDictionary(
                show => show.Key,
                show => ShowRollUp.From(show.ToDictionary(row => row.TranslationState, row => row.Count)));
    }
}
