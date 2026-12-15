using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Models.Api;

namespace Lingarr.Server.Services.Media;

/// <summary>
/// The single place that says which translation states each library filter stands for.
/// </summary>
public static class LibraryFilters
{
    private static readonly TranslationState[] Translated = [TranslationState.Complete];

    private static readonly TranslationState[] ToTranslate =
    [
        TranslationState.Pending,
        TranslationState.InProgress,
        TranslationState.OcrPending
    ];

    private static readonly TranslationState[] WaitingForSource = [TranslationState.AwaitingSource];

    // Together with WaitingForSource this is exactly what the Blocked media page lists.
    private static readonly TranslationState[] NeedsAttention =
    [
        TranslationState.Failed,
        TranslationState.OcrBlocked,
        TranslationState.Stale
    ];

    /// <summary>
    /// The states a filter stands for. Empty for <see cref="LibraryFilter.All"/> and
    /// <see cref="LibraryFilter.Excluded"/>, which are not decided by state.
    /// </summary>
    public static IReadOnlyList<TranslationState> StatesOf(LibraryFilter filter) => filter switch
    {
        LibraryFilter.Translated => Translated,
        LibraryFilter.ToTranslate => ToTranslate,
        LibraryFilter.WaitingForSource => WaitingForSource,
        LibraryFilter.NeedsAttention => NeedsAttention,
        _ => []
    };

    /// <summary>
    /// The group a state belongs to, or null for the states that appear only under All.
    /// </summary>
    public static LibraryFilter? GroupOf(TranslationState state)
    {
        foreach (var group in StateGroups)
        {
            if (StatesOf(group).Contains(state)) return group;
        }
        return null;
    }

    private static readonly LibraryFilter[] StateGroups =
    [
        LibraryFilter.NeedsAttention,
        LibraryFilter.ToTranslate,
        LibraryFilter.WaitingForSource,
        LibraryFilter.Translated
    ];

    /// <summary>
    /// Totals each filter. The state groups count the items Radarr and Sonarr still have, as the
    /// Blocked media page does, so <paramref name="countByState"/> holds those only. Everything
    /// the list shows, missing or not, is in <paramref name="all"/>.
    /// </summary>
    public static LibraryCounts CountsFrom(
        IReadOnlyDictionary<TranslationState, int> countByState,
        int all,
        int excluded)
    {
        int Total(LibraryFilter filter) => StatesOf(filter).Sum(state => countByState.GetValueOrDefault(state));

        return new LibraryCounts
        {
            All = all,
            Translated = Total(LibraryFilter.Translated),
            ToTranslate = Total(LibraryFilter.ToTranslate),
            WaitingForSource = Total(LibraryFilter.WaitingForSource),
            NeedsAttention = Total(LibraryFilter.NeedsAttention),
            Excluded = excluded
        };
    }
}

public static class LibraryFilterQueryExtensions
{
    /// <summary>
    /// Narrows movies to the group a library filter stands for. The state groups leave out
    /// movies that Radarr reported missing, which Blocked media does not list either.
    /// </summary>
    public static IQueryable<Movie> WhereMatches(this IQueryable<Movie> query, LibraryFilter filter)
    {
        switch (filter)
        {
            case LibraryFilter.All:
                return query;
            case LibraryFilter.Excluded:
                return query.Where(movie => movie.ExcludeFromTranslation);
            default:
                var states = LibraryFilters.StatesOf(filter).ToArray();
                return query.WhereNotMissing().Where(movie => states.Contains(movie.TranslationState));
        }
    }

    /// <summary>
    /// Narrows shows to the group a library filter stands for. A show is in the group of the
    /// state rolled up from its episodes, so the groups never share a show.
    /// </summary>
    public static IQueryable<Show> WhereMatches(
        this IQueryable<Show> query,
        LibraryFilter filter,
        IReadOnlyDictionary<int, ShowRollUp> rollUps)
    {
        switch (filter)
        {
            case LibraryFilter.All:
                return query;
            case LibraryFilter.Excluded:
                return query.Where(show => show.ExcludeFromTranslation);
            default:
                var showIds = rollUps
                    .Where(entry => entry.Value.Group == filter)
                    .Select(entry => entry.Key)
                    .ToArray();
                return query.Where(show => showIds.Contains(show.Id));
        }
    }
}
