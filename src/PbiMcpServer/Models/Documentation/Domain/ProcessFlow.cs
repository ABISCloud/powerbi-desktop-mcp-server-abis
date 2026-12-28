namespace PbiMcpServer.Models.Documentation.Domain;

/// <summary>
/// Represents a detected business process flow with steps and table mappings
/// </summary>
public class ProcessFlow
{
    /// <summary>
    /// Name of the detected business process (e.g., "Quality Control", "Manufacturing")
    /// </summary>
    public string ProcessName { get; set; } = string.Empty;
    
    /// <summary>
    /// Ordered list of process steps
    /// </summary>
    public List<ProcessStep> Steps { get; set; } = new();
    
    /// <summary>
    /// Overall process description
    /// </summary>
    public string? Description { get; set; }
}

/// <summary>
/// Represents a single step in a business process
/// </summary>
public class ProcessStep
{
    /// <summary>
    /// Step name (e.g., "Lot Management", "Sample Collection")
    /// </summary>
    public string StepName { get; set; } = string.Empty;
    
    /// <summary>
    /// Step description
    /// </summary>
    public string Description { get; set; } = string.Empty;
    
    /// <summary>
    /// Tables associated with this process step
    /// </summary>
    public List<string> TableNames { get; set; } = new();
    
    /// <summary>
    /// Order/sequence of this step in the process
    /// </summary>
    public int Order { get; set; }
    
    /// <summary>
    /// Key columns that indicate this step (e.g., "lot", "sample", "test")
    /// </summary>
    public List<string> KeyIndicators { get; set; } = new();
}
