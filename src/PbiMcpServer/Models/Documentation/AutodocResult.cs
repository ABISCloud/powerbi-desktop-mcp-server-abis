using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Result model for autodoc generation
/// </summary>
public class AutodocResult
{
    public bool Success { get; set; }
    public string Markdown { get; set; } = string.Empty;
    public string? Error { get; set; }
    public List<string> Warnings { get; } = new();
    public DateTime GeneratedAt { get; set; }
    public Dictionary<string, PhaseResult> PhaseResults { get; } = new();
    
    // New properties for PDF output
    /// <summary>
    /// Path to generated markdown file (if saved)
    /// </summary>
    public string? MarkdownPath { get; set; }
    
    /// <summary>
    /// Path to generated PDF file (if generated)
    /// </summary>
    public string? PdfPath { get; set; }
    
    /// <summary>
    /// Path to generated technical appendix JSON (full DAX/M/RLS code).
    /// </summary>
    public string? TechnicalAppendixJsonPath { get; set; }
    
    /// <summary>
    /// Path to analysis context JSON file (Phase 1 refactor - data extraction only).
    /// Contains all extracted model data for later processing in Phase 2.
    /// </summary>
    public string? AnalysisContextJsonPath { get; set; }
    
    // For split documents
    /// <summary>
    /// Executive summary markdown content (sections 1-6)
    /// </summary>
    public string? ExecutiveSummaryMarkdown { get; set; }
    
    /// <summary>
    /// Path to executive summary PDF (if generated)
    /// </summary>
    public string? ExecutiveSummaryPdfPath { get; set; }
    
    /// <summary>
    /// Technical appendix markdown content (sections 7-23)
    /// </summary>
    public string? TechnicalAppendixMarkdown { get; set; }
    
    /// <summary>
    /// Path to technical appendix PDF (if generated)
    /// </summary>
    public string? TechnicalAppendixPdfPath { get; set; }
    
    /// <summary>
    /// Time taken for PDF conversion in milliseconds
    /// </summary>
    public long? PdfConversionMs { get; set; }
    
    /// <summary>
    /// Analysis context used during generation (for internal use, not serialized)
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public AnalysisContext? Context { get; set; }
    
    /// <summary>
    /// Token usage tracking
    /// </summary>
    public TokenUsageTracker? TokenUsage { get; set; }
    
    /// <summary>
    /// Consulting-equivalent value metrics
    /// </summary>
    public ConsultingValueMetrics? ROIMetrics { get; set; }

    /// <summary>
    /// Description coverage metrics captured during analysis.
    /// </summary>
    public DescriptionCoverage? DescriptionCoverage { get; set; }

    /// <summary>
    /// Report completeness assessment from prerequisites and toon parsing.
    /// </summary>
    public ReportCompleteness? ReportCompleteness { get; set; }

    /// <summary>
    /// Section manifests for generated documents (main or split variants).
    /// </summary>
    public List<SectionManifest> SectionManifests { get; set; } = new();

    /// <summary>
    /// Indicates that the model requires planning before documentation can proceed.
    /// When true, PlanningGuidance contains suggested next steps.
    /// </summary>
    public bool RequiresPlanning { get; set; }

    /// <summary>
    /// Planning guidance when the model is empty or requires setup.
    /// Contains structured guidance for the case planning agent.
    /// </summary>
    public ModelPlanningGuidance? PlanningGuidance { get; set; }
}

/// <summary>
/// Guidance for case planning when a model requires setup before documentation.
/// </summary>
public class ModelPlanningGuidance
{
    /// <summary>
    /// The detected situation (e.g., "empty_model", "no_tables", "no_connection").
    /// </summary>
    public string Situation { get; set; } = string.Empty;

    /// <summary>
    /// Human-readable summary of the situation.
    /// </summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>
    /// Current model state information.
    /// </summary>
    public ModelStateInfo? ModelState { get; set; }

    /// <summary>
    /// Suggested next steps for the user or agent.
    /// </summary>
    public List<PlanningStep> SuggestedSteps { get; set; } = new();

    /// <summary>
    /// Related tools that can help resolve the situation.
    /// </summary>
    public List<string> RelatedTools { get; set; } = new();

    /// <summary>
    /// Additional context or hints for planning agents.
    /// </summary>
    public string? AgentHint { get; set; }
}

/// <summary>
/// Current state information about the connected model.
/// </summary>
public class ModelStateInfo
{
    public string? Server { get; set; }
    public string? DatabaseName { get; set; }
    public int TableCount { get; set; }
    public int MeasureCount { get; set; }
    public int RelationshipCount { get; set; }
    public string? WorkspaceId { get; set; }
    public string? GraphId { get; set; }
    public string? WorkspaceName { get; set; }
}

/// <summary>
/// A suggested planning step with action and description.
/// </summary>
public class PlanningStep
{
    public int Order { get; set; }
    public string Action { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? Tool { get; set; }
    public Dictionary<string, object>? ToolParameters { get; set; }
}
