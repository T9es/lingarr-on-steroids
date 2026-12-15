namespace Lingarr.Server.Models.Api;

/// <summary>Whether the media folders recorded by the last sync can be used from here.</summary>
public record MediaAccessResult(MediaAccessSummary Movies, MediaAccessSummary Episodes);

/// <param name="Items">Movies or episodes known from the last sync.</param>
/// <param name="CheckedFolders">Folders that were opened; a sample on a large library.</param>
/// <param name="UnreadableFolders">Checked folders that are absent or closed to Lingarr.</param>
/// <param name="UnreadableExample">One of those folders.</param>
/// <param name="CanWrite">Whether a file could be created in a readable folder, null if none was.</param>
public record MediaAccessSummary(
    int Items,
    int CheckedFolders,
    int UnreadableFolders,
    string? UnreadableExample,
    bool? CanWrite);
