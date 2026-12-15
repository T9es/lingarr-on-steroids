namespace Lingarr.Server.Models.Api;

/// <summary>
/// How many library items fall into each <see cref="LibraryFilter"/> group. The groups overlap
/// with <see cref="All"/> and with Excluded, but not with each other.
/// </summary>
public class LibraryCounts
{
    public int All { get; init; }
    public int Translated { get; init; }
    public int ToTranslate { get; init; }
    public int WaitingForSource { get; init; }
    public int NeedsAttention { get; init; }
    public int Excluded { get; init; }
}
