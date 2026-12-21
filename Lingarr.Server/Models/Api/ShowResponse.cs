using System.Diagnostics.CodeAnalysis;

namespace Lingarr.Server.Models.Api;

/// <summary>
/// A show as the library list shows it. Its state is rolled up from its episodes.
/// </summary>
public record ShowResponse
{
    public int Id { get; init; }
    public int SonarrId { get; init; }
    public string? SourceInstanceId { get; init; }
    public required string Title { get; init; }
    public required string Path { get; init; }
    public DateTime? DateAdded { get; init; }
    public List<ImageResponse> Images { get; init; } = new();
    public bool ExcludeFromTranslation { get; init; }
    public int? TranslationAgeThreshold { get; init; }
    public bool IsPriority { get; init; }
    public DateTime? PriorityDate { get; init; }

    /// <summary>The state of the show's most urgent episode.</summary>
    public int TranslationState { get; init; }

    /// <summary>Episodes that can be translated, which leaves out excluded ones.</summary>
    public int EpisodeCount { get; init; }

    /// <summary>Episodes that are done.</summary>
    public int TranslatedCount { get; init; }
}

/// <summary>
/// A poster or other picture. The entity points back at its show, which would send the whole show
/// again with every picture.
/// </summary>
public record ImageResponse(int Id, string Type, string Path);

/// <summary>
/// One show with its seasons and episodes, for the panel that opens from the list.
/// </summary>
public record ShowDetailResponse : ShowResponse
{
    [SetsRequiredMembers]
    public ShowDetailResponse(ShowResponse summary) : base(summary)
    {
    }

    public List<SeasonResponse> Seasons { get; init; } = new();
}

public class SeasonResponse
{
    public int Id { get; set; }
    public int SeasonNumber { get; set; }
    public string? Path { get; set; }
    public bool ExcludeFromTranslation { get; set; }
    public int TranslationState { get; set; }
    public int EpisodeCount { get; set; }
    public int TranslatedCount { get; set; }
    public List<EpisodeResponse> Episodes { get; set; } = new();
}

public class EpisodeResponse
{
    public int Id { get; set; }
    public int EpisodeNumber { get; set; }
    public required string Title { get; set; }
    public string? FileName { get; set; }
    public string? Path { get; set; }
    public bool ExcludeFromTranslation { get; set; }
    public int TranslationState { get; set; }
}
