namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Output format for documentation generation
/// </summary>
public enum OutputFormat
{
    /// <summary>
    /// Markdown only (current behavior)
    /// </summary>
    Markdown,
    
    /// <summary>
    /// PDF only
    /// </summary>
    Pdf,
    
    /// <summary>
    /// Both markdown and PDF (default)
    /// </summary>
    Both
}

/// <summary>
/// Document structure for documentation generation
/// </summary>
public enum DocumentStructure
{
    /// <summary>
    /// Single unified document (default)
    /// </summary>
    Unified,
    
    /// <summary>
    /// Split into Executive (sections 1-6) and Technical (sections 7-23)
    /// </summary>
    Split,
    
    /// <summary>
    /// Executive sections only (sections 1-6)
    /// </summary>
    ExecutiveOnly,
    
    /// <summary>
    /// Technical sections only (sections 7-23)
    /// </summary>
    TechnicalOnly,
    
    /// <summary>
    /// Executive sections (1-6) in main body, Technical sections (7-23) in Appendix
    /// </summary>
    UnifiedWithAppendix
}

/// <summary>
/// Request model for autodoc generation
/// </summary>
public class AutodocRequest
{
    /// <summary>
    /// ABIS workspace ID. Auto-detected from active ABIS connection if omitted.
    /// </summary>
    public string? WorkspaceId { get; set; }
    
    /// <summary>
    /// ABIS graph/model ID. Auto-detected from connected Power BI model if omitted.
    /// </summary>
    public string? GraphId { get; set; }
    
    /// <summary>
    /// Auto-generate descriptions for tables/columns/measures that are missing (default: true).
    /// When enabled, AI always generates descriptions for ALL missing items regardless of coverage level.
    /// </summary>
    public bool GenerateMissingDescriptions { get; set; } = true;
    
    /// <summary>
    /// What to generate descriptions for. Default: All (tables, columns, measures).
    /// Can be specified as comma-separated string: "tables,columns,measures" or "tables" for tables only.
    /// </summary>
    public string DescriptionTargets { get; set; } = "tables,columns,measures";
    
    /// <summary>
    /// DEPRECATED: This threshold no longer gates AI generation.
    /// AI always generates descriptions for missing items when GenerateMissingDescriptions is true.
    /// Retained for backward API compatibility only.
    /// </summary>
    [Obsolete("Threshold no longer gates AI generation. AI always enhances missing descriptions.")]
    public int DescriptionCoverageThreshold { get; set; } = 50;
    
    /// <summary>
    /// Skip coverage validation entirely (default: false)
    /// </summary>
    public bool SkipDescriptionValidation { get; set; }
    
    // NOTE: FastMode and SectionsToGenerate were removed as dead code (Dec 2025)
    // These properties were parsed from parameters but never used in processing
    
    /// <summary>
    /// Output format: markdown, pdf, or both (default: both)
    /// </summary>
    public OutputFormat OutputFormat { get; set; } = OutputFormat.Both;
    
    /// <summary>
    /// Document structure: unified, split, executive_only, or technical_only (default: unified)
    /// </summary>
    public DocumentStructure DocumentStructure { get; set; } = DocumentStructure.Unified;
    
    /// <summary>
    /// Output directory for generated files (default: ~/outputs)
    /// </summary>
    public string? OutputDirectory { get; set; }
    
    /// <summary>
    /// Client ID from ABIS workspace slice (for context validation)
    /// </summary>
    public string? ClientId { get; set; }
    
    /// <summary>
    /// Project ID from ABIS workspace slice (for context validation)
    /// </summary>
    public string? ProjectId { get; set; }
    
    /// <summary>
    /// Environment (DEV/QA/PROD) from ABIS workspace slice
    /// </summary>
    public string? Environment { get; set; }
    
    /// <summary>
    /// Model ID for context tracking
    /// </summary>
    public string? ModelId { get; set; }
    
    /// <summary>
    /// Expected workspace ID (for validation - if different, show warning)
    /// </summary>
    public string? ExpectedWorkspaceId { get; set; }

    /// <summary>
    /// When true, a model identity mismatch (header vs model database ID) will mark the run as invalid.
    /// </summary>
    public bool StrictIdentityValidation { get; set; } = false;
    
    // === Resolved Context (populated during Phase 0) ===
    
    /// <summary>
    /// Resolved workspace name from ABIS (populated during execution)
    /// </summary>
    public string? WorkspaceName { get; set; }
    
    /// <summary>
    /// Resolved model name from Power BI (populated during execution)
    /// </summary>
    public string? ModelName { get; set; }
    
    /// <summary>
    /// Resolved project name from ABIS (populated during execution)
    /// </summary>
    public string? ProjectName { get; set; }
    
    /// <summary>
    /// Resolved client name from ABIS (populated during execution)
    /// </summary>
    public string? ClientName { get; set; }
    
}
