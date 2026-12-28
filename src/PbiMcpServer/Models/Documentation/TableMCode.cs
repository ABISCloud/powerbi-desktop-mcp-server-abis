namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Power Query M code information for a table
/// </summary>
public class TableMCode
{
    public string TableName { get; set; } = string.Empty;
    public string MCode { get; set; } = string.Empty;
    public string StorageMode { get; set; } = string.Empty;
    public List<MCodeIssue> Issues { get; set; } = new();

    public AnalysisAvailability Availability { get; set; } = AnalysisAvailability.Available();
}

/// <summary>
/// Issue detected in Power Query M code
/// </summary>
public class MCodeIssue
{
    public string Severity { get; set; } = string.Empty; // Critical, Medium, Low
    public string Issue { get; set; } = string.Empty;
}
