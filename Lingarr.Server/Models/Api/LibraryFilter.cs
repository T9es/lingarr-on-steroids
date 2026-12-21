namespace Lingarr.Server.Models.Api;

/// <summary>
/// The groups the library pages narrow a list to. Each group stands for a fixed set of
/// translation states (see <c>LibraryFilters</c>), chosen so that the library and the
/// Translations page count the same items.
/// </summary>
public enum LibraryFilter
{
    /// <summary>Everything, whatever its state.</summary>
    All,

    /// <summary>Every wanted language is there.</summary>
    Translated,

    /// <summary>Waiting for a translation, or being translated or OCR'd right now.</summary>
    ToTranslate,

    /// <summary>No source subtitle yet. A normal state while a download is pending.</summary>
    WaitingForSource,

    /// <summary>A person has to look: a failed translation, blocked OCR or stale analysis.</summary>
    NeedsAttention,

    /// <summary>Left out of translation by the user, whatever its state.</summary>
    Excluded
}
