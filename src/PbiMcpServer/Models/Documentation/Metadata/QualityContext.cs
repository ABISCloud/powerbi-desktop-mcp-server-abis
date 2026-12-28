using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Metadata;

/// <summary>
/// Quality metrics for a table/measure derived from ABIS code quality analysis.
/// </summary>
public class QualityContext
{
    public double? MaintainabilityScore { get; set; }
    public string? MaintainabilityLevel { get; set; }
    public double? PerformanceRating { get; set; }
    public List<string> BestPracticeViolations { get; set; } = new();
    public List<string> OptimizationOpportunities { get; set; } = new();
}

