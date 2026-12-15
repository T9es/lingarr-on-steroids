using Lingarr.Core.Entities;
using Lingarr.Core.Interfaces;
using Lingarr.Server.Interfaces.Services.Subtitle;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// Decides whether a short-form media file's runtime should relax the "enough dialogue" check
/// on its embedded source subtitles.
/// <para>
/// Source selection rejects an extracted track below
/// <see cref="SubtitleExtractionService.MinimumDialogueEntries"/> entries as signs and songs. A
/// four minute episode has about 45 entries of real dialogue, so once its track has been extracted
/// Lingarr would refuse to translate it again (a new target language, a deleted output, a changed
/// source). Telling source selection the runtime scales the check down for such media.
/// </para>
/// <para>
/// The runtime is only passed on when it lowers the check. The runtime-aware check also climbs to
/// 100 entries for long media, and handing that to the processor would reject sources it accepts
/// today. Everything else keeps the fixed check, as before.
/// </para>
/// </summary>
public static class ShortFormSourceRuntime
{
    /// <summary>
    /// Returns the runtime to pass to source selection, or null to keep the fixed check. The
    /// runtime is only read when an extracted candidate is under the fixed check, so media without
    /// one is never probed.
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

        if (!candidates.Any(IsExtractedAndSparse))
        {
            return null;
        }

        var mediaFilePath = SourceSubtitleResolver.ResolveMediaFilePath(media.Path, media.FileName);
        if (mediaFilePath == null)
        {
            return null;
        }

        var durationSeconds = await durationProvider.GetDurationSecondsAsync(mediaFilePath, cancellationToken);
        return LowersTheCheck(durationSeconds) ? durationSeconds : null;
    }

    private static bool IsExtractedAndSparse(EmbeddedSubtitle candidate)
    {
        var readablePath = candidate.GetReadableSourcePath();
        return !string.IsNullOrWhiteSpace(readablePath) &&
               File.Exists(readablePath) &&
               SubtitleExtractionService.IsSparseSubtitle(readablePath);
    }

    private static bool LowersTheCheck(double? durationSeconds)
    {
        return SubtitleExtractionService.GetMinimumDialogueEntries(durationSeconds) <
               SubtitleExtractionService.MinimumDialogueEntries;
    }
}
