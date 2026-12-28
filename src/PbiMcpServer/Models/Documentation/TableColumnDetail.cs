namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Detailed information about a table column
/// </summary>
public class TableColumnDetail
{
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public string Format { get; set; } = string.Empty;
    
    /// <summary>
    /// Element type: "Key Column", "Column", or "Measure"
    /// </summary>
    public string ElementType { get; set; } = "Column";
    
    /// <summary>
    /// Scope: "Lot", "Sample", "Test", or "General"
    /// </summary>
    public string Scope { get; set; } = string.Empty;
    
    /// <summary>
    /// Business meaning/description of the column
    /// </summary>
    public string BusinessMeaning { get; set; } = string.Empty;
    
    /// <summary>
    /// Impact on decision-making
    /// </summary>
    public string DecisionImpact { get; set; } = string.Empty;
    
    /// <summary>
    /// Who uses this column (e.g., "All", "Executive", "Analyst")
    /// </summary>
    public string UsedBy { get; set; } = "All";
}

/// <summary>
/// Missing element that should be added to a table
/// </summary>
public class MissingElement
{
    /// <summary>
    /// Element type: "Calculated Column" or "Measure"
    /// </summary>
    public string ElementType { get; set; } = string.Empty;
    
    /// <summary>
    /// Suggested name for the missing element
    /// </summary>
    public string Name { get; set; } = string.Empty;
    
    /// <summary>
    /// Why this element is needed
    /// </summary>
    public string WhyNeeded { get; set; } = string.Empty;
    
    /// <summary>
    /// Impact on decision-making if this element is added
    /// </summary>
    public string DecisionImpact { get; set; } = string.Empty;
}
