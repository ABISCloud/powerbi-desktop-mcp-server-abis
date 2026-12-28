using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Models.Documentation.Domain;

/// <summary>
/// Analysis result for a table
/// </summary>
public class TableAnalysis
{
    public string TableName { get; set; } = string.Empty;
    public string Domain { get; set; } = string.Empty; // QC, QA, Process, etc.
    public string Type { get; set; } = string.Empty; // Business, Date, Calculated
    public string StorageMode { get; set; } = string.Empty;
    public int ColumnCount { get; set; }
    public string? Description { get; set; }
    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);
    
    /// <summary>
    /// Detailed column information with business semantics
    /// </summary>
    public List<TableColumnDetail> ColumnDetails { get; set; } = new();
    
    /// <summary>
    /// Missing elements that should be added to this table
    /// </summary>
    public List<MissingElement> MissingElements { get; set; } = new();
}
