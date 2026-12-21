using System.Text.Json.Serialization;
using Lingarr.Core.Enum;

namespace Lingarr.Server.Models;

/// <summary>The kind of problem a library check finding belongs to.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<LibraryCheckGroup>))]
public enum LibraryCheckGroup
{
    Missing,
    Outdated,
    Incomplete,
    WrongLanguage,
    Formatting,
    BadSource
}

/// <summary>One problem found with one movie or episode.</summary>
public class LibraryCheckFinding
{
    /// <summary>Stable across runs for the same media, language, problem and file.</summary>
    public string Id { get; set; } = string.Empty;

    public LibraryCheckGroup Group { get; set; }

    /// <summary>What exactly is wrong; the client turns it into a sentence.</summary>
    public string Code { get; set; } = string.Empty;

    public int MediaId { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<MediaType>))]
    public MediaType MediaType { get; set; }

    public string Title { get; set; } = string.Empty;

    public string? SourceLanguage { get; set; }

    /// <summary>Empty when the problem is with the source and so affects every language.</summary>
    public string TargetLanguage { get; set; } = string.Empty;

    public string? TargetPath { get; set; }

    public int? SourceEntries { get; set; }

    public int? TargetEntries { get; set; }

    /// <summary>Output format that is missing, such as "srt".</summary>
    public string? Format { get; set; }

    public string? Detail { get; set; }

    public List<string> Samples { get; set; } = [];

    /// <summary>A translation for it is waiting or running. Computed when the result is read.</summary>
    public bool IsQueued { get; set; }

    /// <summary>Translated again since the check read the files.</summary>
    public bool TranslatedSince { get; set; }
}

/// <summary>The outcome of the last library check.</summary>
public class LibraryCheckResult
{
    public DateTime CompletedAt { get; set; }

    public int Checked { get; set; }

    /// <summary>Items whose files could not be compared because no source was readable.</summary>
    public int NotCompared { get; set; }

    public int Failed { get; set; }

    public List<LibraryCheckFinding> Findings { get; set; } = [];

    public int IgnoredCount { get; set; }
}

/// <summary>Progress of a running library check.</summary>
public class LibraryCheckProgress
{
    public bool IsRunning { get; set; }

    public int Processed { get; set; }

    public int Total { get; set; }

    public bool Failed { get; set; }
}

/// <summary>The progress and the last result, as the client reads them.</summary>
public record LibraryCheckStatus(LibraryCheckProgress Progress, LibraryCheckResult? Result);

/// <summary>Findings picked by their IDs.</summary>
public record LibraryCheckSelection(List<string> Ids);

/// <summary>How many translations a re-translate request actually queued.</summary>
public record LibraryCheckRequeueResult(int Queued);
