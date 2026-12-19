using Lingarr.Core.Entities;
using Lingarr.Core.Interfaces;
using Lingarr.Server.Interfaces.Services.Subtitle;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// Resolves the runtime that source selection needs to judge whether a track has enough dialogue.
/// <para>
/// Every caller that selects an embedded source must pass it. The translation job checks tracks
/// against the runtime: about 10 entries for a four minute episode, 100 for a film. A caller that
/// leaves it out uses a fixed 50 instead, picks a different track than the job, and the media is
/// queued again and again for a source that is refused every time.
/// </para>
/// </summary>
public static class SourceSelectionRuntime
{
    /// <summary>Above this many entries a track is long enough for any runtime.</summary>
    internal static readonly int HighestMinimum =
        SubtitleExtractionService.GetMinimumDialogueEntries(TimeSpan.FromHours(1).TotalSeconds);

    /// <summary>
    /// Returns the runtime to pass to source selection. It is only read when it can change the
    /// answer, so it is null, and the media file is not probed, while no candidate is known to be short.
    /// </summary>
    public static async Task<double?> ResolveAsync(
        IMediaDurationProvider? durationProvider,
        IMedia media,
        IEnumerable<EmbeddedSubtitle> candidates,
        CancellationToken cancellationToken = default)
    {
        if (durationProvider == null)
        {
            return null;
        }

        if (!candidates.Any(candidate => candidate.GetKnownEntryCount() < HighestMinimum))
        {
            return null;
        }

        var mediaFilePath = SourceSubtitleResolver.ResolveMediaFilePath(media.Path, media.FileName);
        return mediaFilePath == null
            ? null
            : await durationProvider.GetDurationSecondsAsync(mediaFilePath, cancellationToken);
    }
}
