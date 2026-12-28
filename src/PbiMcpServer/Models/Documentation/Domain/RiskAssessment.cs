namespace PbiMcpServer.Models.Documentation.Domain;

/// <summary>
/// Risk assessment result
/// </summary>
public class RiskAssessment
{
    public List<PerformanceRisk> PerformanceRisks { get; } = new();
    public List<DesignIssue> DesignIssues { get; } = new();
    public List<DataTypeMismatch> DataTypeMismatches { get; } = new();
    public List<string> MissingMeasures { get; } = new();
    public List<string> RedundancyOpportunities { get; } = new();
}

/// <summary>
/// Performance risk identified
/// </summary>
public class PerformanceRisk
{
    public string TableName { get; set; } = string.Empty;
    public string RiskType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty; // High, Medium, Low
}

/// <summary>
/// Design issue identified
/// </summary>
public class DesignIssue
{
    public string IssueType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Impact { get; set; } = string.Empty;
}

/// <summary>
/// Data type mismatch in relationships
/// </summary>
public class DataTypeMismatch
{
    public string RelationshipName { get; set; } = string.Empty;
    public string FromColumn { get; set; } = string.Empty;
    public string ToColumn { get; set; } = string.Empty;
    public string FromType { get; set; } = string.Empty;
    public string ToType { get; set; } = string.Empty;
}
