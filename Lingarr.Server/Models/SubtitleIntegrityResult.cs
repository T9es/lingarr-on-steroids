namespace Lingarr.Server.Models;

/// <summary>
/// Detailed result of comparing a translated subtitle against its selected source.
/// </summary>
public class SubtitleIntegrityCheckResult
{
    public bool IsValid { get; set; }
    public string Reason { get; set; } = string.Empty;
    public int? SourceEntryCount { get; set; }
    public int? TargetEntryCount { get; set; }
    public int? MinimumTargetEntryCount { get; set; }
}
