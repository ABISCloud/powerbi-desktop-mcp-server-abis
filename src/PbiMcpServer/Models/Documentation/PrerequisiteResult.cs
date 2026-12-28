using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Result of prerequisite validation phase
/// IMPORTANT: NO FALLBACKS. If any prerequisite fails, the entire operation fails.
/// </summary>
public class PrerequisiteResult
{
    /// <summary>
    /// Whether autodoc can proceed (always false if any prerequisite fails - NO FALLBACKS)
    /// </summary>
    public bool CanProceed { get; set; }
    
    /// <summary>
    /// Execution mode (always Full - ModelOnly mode has been removed, NO FALLBACKS)
    /// </summary>
    public ExecutionMode ExecutionMode { get; set; }
    
    /// <summary>
    /// Warnings about prerequisites (DEPRECATED - system now fails hard instead of warning)
    /// </summary>
    public List<string> Warnings { get; set; } = new();
    
    /// <summary>
    /// Errors that prevent execution (any error causes complete failure - NO FALLBACKS)
    /// </summary>
    public List<string> Errors { get; set; } = new();
    
    /// <summary>
    /// Whether ABIS Desktop MCP is available
    /// </summary>
    public bool AbisAvailable { get; set; }

    /// <summary>
    /// ABIS slice fetch outcomes captured during prerequisites.
    /// </summary>
    public List<AbisSliceResult> AbisSlices { get; set; } = new();

    /// <summary>
    /// Report completeness signal gathered during prerequisites.
    /// </summary>
    public ReportCompleteness? ReportCompleteness { get; set; }
}


