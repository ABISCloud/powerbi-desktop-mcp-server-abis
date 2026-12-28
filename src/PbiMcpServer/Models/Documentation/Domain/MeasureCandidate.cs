namespace PbiMcpServer.Models.Documentation.Domain;

/// <summary>
/// Recommended measure candidate
/// </summary>
public class MeasureCandidate
{
    public string Name { get; set; } = string.Empty;
    public string SourceTable { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty; // Count, KPI, Duration, etc.
    public string DaxPattern { get; set; } = string.Empty;
    public string Stakeholder { get; set; } = string.Empty;
    public string DecisionIntent { get; set; } = string.Empty;
    public int Phase { get; set; } // 1-5
    public string Priority { get; set; } = string.Empty; // Essential, High, Medium, Low
}
