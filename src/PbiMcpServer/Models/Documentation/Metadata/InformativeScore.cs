namespace PbiMcpServer.Models.Documentation.Metadata;

/// <summary>
/// Represents the informative score and usage metrics for a model entity (table, column, measure).
/// Calculated based on report usage frequency and visual binding patterns.
/// </summary>
public class InformativeScore
{
    /// <summary>
    /// Overall informative score (0-100) indicating entity importance based on report usage.
    /// - 0: Unused (not in any visuals)
    /// - 1-25: Low usage (1 visual)
    /// - 26-50: Medium usage (2-4 visuals)
    /// - 51-75: High usage (5-9 visuals)
    /// - 76-100: Critical usage (10+ visuals)
    /// </summary>
    public int Score { get; set; }
    
    /// <summary>
    /// Number of visuals using this entity across all report pages.
    /// </summary>
    public int VisualCount { get; set; }
    
    /// <summary>
    /// Number of report pages where this entity is used.
    /// </summary>
    public int PageCount { get; set; }
    
    /// <summary>
    /// Number of reports using this entity (typically 1 in single-report models).
    /// </summary>
    public int ReportCount { get; set; }
    
    /// <summary>
    /// Whether this entity is high priority (score > 70).
    /// </summary>
    public bool IsHighPriority { get; set; }
    
    /// <summary>
    /// Human-readable usage level: "Critical", "High", "Medium", "Low", "Unused".
    /// </summary>
    public string UsageLevel { get; set; } = "Unknown";
}

