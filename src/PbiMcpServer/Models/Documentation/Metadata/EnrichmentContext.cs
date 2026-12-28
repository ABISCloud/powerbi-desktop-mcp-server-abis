using System.Text.Json.Nodes;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Models.Documentation.Metadata;

/// <summary>
/// Container for all contextual data needed to enrich descriptions with business,
/// usage, and lineage perspectives. Extracted from AnalysisContext.SharedState.
/// </summary>
public class EnrichmentContext
{
    /// <summary>
    /// ABIS workspace slice containing business metadata and domain context.
    /// </summary>
    public JsonNode? WorkspaceSlice { get; set; }
    
    /// <summary>
    /// ABIS graph lineage slice containing dependency information and impact analysis.
    /// </summary>
    public JsonNode? GraphLineageSlice { get; set; }
    
    /// <summary>
    /// ABIS TOON report slice containing visual binding and canvas layout information.
    /// </summary>
    public JsonNode? ToonReportSlice { get; set; }
    
    /// <summary>
    /// Parsed report page analysis result containing entity usage patterns and visual distribution.
    /// </summary>
    public ReportPageAnalysisResult? ReportAnalysis { get; set; }
    
    /// <summary>
    /// Whether ABIS context is available for enrichment.
    /// </summary>
    public bool HasAbisContext => WorkspaceSlice != null || GraphLineageSlice != null || ToonReportSlice != null;
    
    /// <summary>
    /// Whether report usage data is available for informative scoring.
    /// </summary>
    public bool HasReportUsageData => ReportAnalysis != null && ReportAnalysis.DataAvailable;
}

