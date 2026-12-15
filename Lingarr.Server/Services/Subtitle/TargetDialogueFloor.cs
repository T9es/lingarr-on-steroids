using Lingarr.Core.Interfaces;
using Lingarr.Server.Interfaces.Services.Subtitle;
using Lingarr.Server.Models.FileSystem;

namespace Lingarr.Server.Services.Subtitle;

/// <summary>
/// Decides how many dialogue entries a target-language subtitle file needs before Lingarr
/// accepts it as the translation of a media file.
/// <para>
/// A fixed 50 entries rejects complete translations of short-form episodes (a four minute
/// episode has about 45), so Lingarr would translate them again. The floor therefore shrinks
/// with the runtime, and never grows past 50, so long media is judged as before.
/// </para>
/// <para>
/// The media state check and the translation processor must use this one decision for the
/// same media. When they differ, one says "translated" while the other queues another
/// translation.
/// </para>
/// </summary>
public static class TargetDialogueFloor
{
    /// <summary>
    /// Resolves the floor for <paramref name="media"/>. Returns the fixed legacy floor unless a
    /// target-language file is under it, so the runtime is only probed when it can change the answer.
    /// </summary>
    public static async Task<int> ResolveAsync(
        IMediaDurationProvider? durationProvider,
        IMedia media,
        IEnumerable<Subtitles> externalSubtitles,
        IReadOnlyCollection<string> targetLanguages,
        CancellationToken cancellationToken = default)
    {
        const int legacyFloor = SubtitleExtractionService.MinimumDialogueEntries;

        if (durationProvider == null)
        {
            return legacyFloor;
        }

        var hasSparseTargetFile = externalSubtitles.Any(subtitle =>
            targetLanguages.Any(target => SubtitleLanguageHelper.LanguageMatches(subtitle.Language, target)) &&
            ExternalSubtitleCandidateHelper.IsSparseSubtitleFile(subtitle, legacyFloor));
        if (!hasSparseTargetFile)
        {
            return legacyFloor;
        }

        var mediaFilePath = SourceSubtitleResolver.ResolveMediaFilePath(media.Path, media.FileName);
        if (mediaFilePath == null)
        {
            return legacyFloor;
        }

        var durationSeconds = await durationProvider.GetDurationSecondsAsync(mediaFilePath, cancellationToken);
        return SubtitleExtractionService.GetMinimumTargetDialogueEntries(durationSeconds);
    }
}
