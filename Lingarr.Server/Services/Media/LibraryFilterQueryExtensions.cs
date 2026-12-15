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
    /// Totals each filter from the number of items in every translation state.
    /// </summary>
    public static LibraryCounts CountsFrom(
        IReadOnlyDictionary<TranslationState, int> countByState,
        int excluded)
    {
        int Total(LibraryFilter filter) => StatesOf(filter).Sum(state => countByState.GetValueOrDefault(state));

        return new LibraryCounts
        {
            All = countByState.Values.Sum(),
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
    /// Narrows movies to the group a library filter stands for.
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
                return query.Where(movie => states.Contains(movie.TranslationState));
        }
    }
}
