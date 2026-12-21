using Lingarr.Core.Entities;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>What is known about an embedded track without reading it from the media file again.</summary>
internal static class SubtitleTrackFacts
{
    /// <summary>
    /// The entry count of the readable copy on disk, or the stored one once that copy was cleaned
    /// up. Null when the track was never read.
    /// </summary>
    public static int? GetKnownEntryCount(this EmbeddedSubtitle track)
    {
        var readablePath = track.GetReadableSourcePath();
        if (!string.IsNullOrWhiteSpace(readablePath) && File.Exists(readablePath))
        {
            var count = SubtitleExtractionService.CountSubtitleEntries(readablePath);
            if (count >= 0)
            {
                return count;
            }
        }

        return track.IsTextBased ? track.EntryCount : null;
    }

    /// <summary>
    /// Ties the values about to be stored to the media file they were read from. Values read from
    /// another file are dropped. Returns false when the media file cannot be identified.
    /// </summary>
    public static bool TryBindToMediaFile(this EmbeddedSubtitle track, string? mediaFilePath)
    {
        var fingerprint = MediaFileFingerprint.Create(mediaFilePath);
        if (fingerprint == null)
        {
            return false;
        }

        if (track.MeasuredMediaFingerprint != fingerprint)
        {
            track.MeasuredMediaFingerprint = fingerprint;
            track.EntryCount = null;
            track.DialogueEntryCount = null;
        }

        return true;
    }

    /// <summary>
    /// Whether the track is flagged as forced but nobody has looked inside yet. Anime releases flag
    /// full dialogue tracks this way, so it may still be a usable source.
    /// </summary>
    public static bool IsUnverifiedForcedDialogue(this EmbeddedSubtitle track)
    {
        return track.IsTextBased &&
               track.IsForced &&
               track.GetKnownEntryCount() == null &&
               track.DialogueEntryCount == null &&
               string.Equals(
                   SubtitleLanguageHelper.DetermineSubtitleType(track),
                   SubtitleLanguageHelper.TypeForced,
                   StringComparison.OrdinalIgnoreCase);
    }
}
