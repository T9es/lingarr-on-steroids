using System.Text.Json;
using Lingarr.Core.Data;
using Lingarr.Core.Entities;
using Lingarr.Core.Enum;
using Lingarr.Server.Models.FileSystem;
using Microsoft.EntityFrameworkCore;

namespace Lingarr.Server.Services.Subtitle;

public static class MediaSubtitleMatcher
{
    public static HashSet<string> ExtractGeneratedPaths(IEnumerable<TranslationRequest> requests)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var request in requests)
        {
            if (string.IsNullOrWhiteSpace(request.GeneratedSubtitlePaths))
            {
                continue;
            }

            try
            {
                foreach (var path in JsonSerializer.Deserialize<List<string>>(request.GeneratedSubtitlePaths) ?? [])
                {
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        paths.Add(path);
                    }
                }
            }
            catch (JsonException)
            {
                foreach (var path in request.GeneratedSubtitlePaths.Split(
                             [';', '|', '\n', '\r'],
                             StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    paths.Add(path);
                }
            }
        }

        return paths;
    }

    /// <summary>
    /// The files these requests wrote, with the language each was translated into. That language is
    /// the only record of it when file names leave the language out.
    /// </summary>
    public static Dictionary<string, string> ExtractGeneratedLanguages(IEnumerable<TranslationRequest> requests)
    {
        var languages = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var request in requests)
        {
            foreach (var path in ExtractGeneratedPaths([request]))
            {
                languages[NormalizePath(path)] = request.TargetLanguage;
            }
        }

        return languages;
    }

    /// <summary>
    /// The subtitles that belong to the media file. A file Lingarr wrote gets the language it was
    /// translated into when its name does not say.
    /// </summary>
    public static List<Subtitles> FilterMatchingSubtitles(
        string? mediaFileName,
        IEnumerable<Subtitles> subtitles,
        IReadOnlyDictionary<string, string>? knownGeneratedLanguages = null)
    {
        if (string.IsNullOrWhiteSpace(mediaFileName))
        {
            return [];
        }

        var mediaNameNoExt = Path.GetFileNameWithoutExtension(mediaFileName);
        var knownLanguages = knownGeneratedLanguages ?? new Dictionary<string, string>();

        var matching = subtitles
            .Where(subtitle =>
                subtitle.FileName.StartsWith(mediaFileName + ".", StringComparison.OrdinalIgnoreCase)
                || subtitle.FileName.Equals(mediaFileName, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(mediaNameNoExt)
                    && subtitle.FileName.StartsWith(mediaNameNoExt + ".", StringComparison.OrdinalIgnoreCase))
                || (!string.IsNullOrWhiteSpace(subtitle.Path)
                    && knownLanguages.ContainsKey(NormalizePath(subtitle.Path))))
            .GroupBy(subtitle => NormalizePath(subtitle.Path), StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .ToList();

        FillMissingLanguages(matching, knownLanguages);
        return matching;
    }

    /// <summary>
    /// The files written for a folder item, with the language each was translated into.
    /// </summary>
    public static async Task<Dictionary<string, string>> GetGeneratedLanguagesForFolderItemAsync(
        LingarrDbContext dbContext,
        int customMediaItemId) =>
        ExtractGeneratedLanguages(await dbContext.TranslationRequests
            .AsNoTracking()
            .Where(request => request.CustomMediaItemId == customMediaItemId &&
                              request.Status == TranslationStatus.Completed &&
                              request.GeneratedSubtitlePaths != null)
            .ToListAsync());

    /// <summary>
    /// Gives the files Lingarr wrote the language they were translated into, when their names leave it out.
    /// </summary>
    public static void FillMissingLanguages(
        IEnumerable<Subtitles> subtitles,
        IReadOnlyDictionary<string, string> knownGeneratedLanguages)
    {
        foreach (var subtitle in subtitles.Where(subtitle => string.IsNullOrWhiteSpace(subtitle.Language)))
        {
            subtitle.Language = knownGeneratedLanguages.GetValueOrDefault(
                NormalizePath(subtitle.Path),
                subtitle.Language);
        }
    }

    public static string NormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return string.Empty;
        }

        try
        {
            return Path.GetFullPath(path).Trim();
        }
        catch
        {
            return path.Trim();
        }
    }
}
