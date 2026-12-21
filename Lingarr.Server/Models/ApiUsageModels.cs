namespace Lingarr.Server.Models;

/// <summary>
/// API calls made on one UTC day
/// </summary>
public class DailyUsage
{
    public DateOnly Date { get; set; }
    public int CallCount { get; set; }
    public int FailedCount { get; set; }
}

/// <summary>
/// Totals for a set of API calls
/// </summary>
public class UsageTotals
{
    public int TotalCalls { get; set; }
    public int FailedCount { get; set; }
    public int TotalTokens { get; set; }
    public double AverageResponseTime { get; set; }
}

/// <summary>
/// API usage over the last seven UTC days, today included
/// </summary>
public class ApiUsageStatus
{
    public UsageTotals Total { get; set; } = new();

    /// <summary>
    /// Always seven entries, oldest first, today last
    /// </summary>
    public List<DailyUsage> Days { get; set; } = new();

    public Dictionary<string, UsageTotals> ByService { get; set; } = new();
}
