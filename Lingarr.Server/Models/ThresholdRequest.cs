using Lingarr.Core.Enum;

namespace Lingarr.Server.Models;

public class ThresholdRequest
{
    public MediaType MediaType { get; set; }
    public int Id { get; set; }
    /// <summary>The delay in hours, or null to use the general setting again.</summary>
    public int? Hours { get; set; }
}