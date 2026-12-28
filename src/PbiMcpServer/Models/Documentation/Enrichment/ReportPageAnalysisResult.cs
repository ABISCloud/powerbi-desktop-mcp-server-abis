using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Enrichment;

/// <summary>
/// Result from report page analysis phase.
/// Contains comprehensive report structure and usage data from ABIS TOON slice.
/// </summary>
public class ReportPageAnalysisResult
{
    /// <summary>
    /// Whether ABIS TOON report data was available for analysis.
    /// </summary>
    public bool DataAvailable { get; set; }
    
    /// <summary>
    /// Reason if data is not available.
    /// </summary>
    public string? UnavailableReason { get; set; }
    
    /// <summary>
    /// Report name or identifier.
    /// </summary>
    public string ReportName { get; set; } = "current";
    
    /// <summary>
    /// Total number of pages in the report.
    /// </summary>
    public int PageCount { get; set; }
    
    /// <summary>
    /// Total number of visuals across all pages.
    /// </summary>
    public int TotalVisuals { get; set; }
    
    /// <summary>
    /// Number of unique entities (tables/columns/measures) used in report.
    /// </summary>
    public int UniqueEntities { get; set; }
    
    /// <summary>
    /// Summary statistics for the report.
    /// </summary>
    public ReportAnalysisSummary Summary { get; set; } = new();
    
    /// <summary>
    /// Detailed analysis of each report page.
    /// </summary>
    public List<ReportPageDetail> Pages { get; set; } = new();
    
    /// <summary>
    /// Distribution of visual types across the report.
    /// </summary>
    public Dictionary<string, int> VisualTypeDistribution { get; set; } = new();
    
    /// <summary>
    /// Entity usage analysis (tables, columns, measures used).
    /// </summary>
    public ReportEntityUsage EntityUsage { get; set; } = new();
    
    /// <summary>
    /// Report design quality indicators and recommendations.
    /// </summary>
    public ReportDesignAnalysis DesignAnalysis { get; set; } = new();
    
    /// <summary>
    /// Filter analysis for the report.
    /// </summary>
    public ReportFilterAnalysis FilterAnalysis { get; set; } = new();
    
    /// <summary>
    /// Canvas layout analysis with density, alignment, balance scores and overlap detection.
    /// </summary>
    public CanvasLayoutAnalysis? CanvasAnalysis { get; set; }
}

/// <summary>
/// Summary statistics for the report.
/// </summary>
public class ReportAnalysisSummary
{
    public int TablesUsed { get; set; }
    public int MeasuresUsed { get; set; }
    public int ColumnsUsed { get; set; }
    public double AverageVisualsPerPage { get; set; }
    public int MaxVisualsOnPage { get; set; }
    public string MostCommonVisualType { get; set; } = string.Empty;
    public int UniqueVisualTypes { get; set; }
    
    // Filter statistics
    public int TotalFilters { get; set; }
    public int ReportLevelFilters { get; set; }
    public int PageLevelFilters { get; set; }
    public int VisualLevelFilters { get; set; }
    public int SlicerCount { get; set; }
}

/// <summary>
/// Detailed analysis of a single report page.
/// </summary>
public class ReportPageDetail
{
    public string PageId { get; set; } = string.Empty;
    public string PageName { get; set; } = string.Empty;
    public int Ordinal { get; set; }
    public int VisualCount { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public string DisplayOption { get; set; } = string.Empty;
    
    /// <summary>
    /// Visual types used on this page with counts.
    /// </summary>
    public Dictionary<string, int> VisualTypes { get; set; } = new();
    
    /// <summary>
    /// List of visuals on this page (for detailed mode).
    /// </summary>
    public List<ReportVisualDetail> Visuals { get; set; } = new();
    
    /// <summary>
    /// Page-level design observations.
    /// </summary>
    public List<string> DesignNotes { get; set; } = new();
    
    /// <summary>
    /// Page-level filters applied to this page.
    /// </summary>
    public List<ReportFilterInfo> PageFilters { get; set; } = new();
    
    /// <summary>
    /// Count of slicers on this page.
    /// </summary>
    public int SlicerCount { get; set; }
}

/// <summary>
/// Detailed information about a visual.
/// </summary>
public class ReportVisualDetail
{
    public string VisualId { get; set; } = string.Empty;
    public int Index { get; set; }
    public string Type { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public int ZIndex { get; set; }
    public int FilterCount { get; set; }
    public int EntityCount { get; set; }
    
    /// <summary>
    /// Filters applied to this visual.
    /// </summary>
    public List<ReportFilterInfo> Filters { get; set; } = new();
    
    /// <summary>
    /// Visual configurations (conditional formatting, tooltips, etc.).
    /// </summary>
    public List<string> Configurations { get; set; } = new();
}

/// <summary>
/// Entity usage analysis for the report.
/// </summary>
public class ReportEntityUsage
{
    public List<string> TablesUsed { get; set; } = new();
    public List<ReportMeasureUsage> MeasuresUsed { get; set; } = new();
    public List<ReportColumnUsage> ColumnsUsed { get; set; } = new();
    
    /// <summary>
    /// Entity usage heat map (entity name -> visual count).
    /// </summary>
    public Dictionary<string, int> EntityHeatMap { get; set; } = new();
}

/// <summary>
/// Measure usage in report.
/// </summary>
public class ReportMeasureUsage
{
    public string Name { get; set; } = string.Empty;
    public string Table { get; set; } = string.Empty;
    public int? VisualsUsing { get; set; }
}

/// <summary>
/// Column usage in report.
/// </summary>
public class ReportColumnUsage
{
    public string Table { get; set; } = string.Empty;
    public string Column { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public int? VisualsUsing { get; set; }
}

/// <summary>
/// Report design quality analysis.
/// </summary>
public class ReportDesignAnalysis
{
    /// <summary>
    /// Overall design score (0-100).
    /// </summary>
    public int DesignScore { get; set; }
    
    /// <summary>
    /// Design strengths identified.
    /// </summary>
    public List<string> Strengths { get; set; } = new();
    
    /// <summary>
    /// Design improvement recommendations.
    /// </summary>
    public List<string> Recommendations { get; set; } = new();
    
    /// <summary>
    /// Potential issues identified.
    /// </summary>
    public List<ReportDesignIssue> Issues { get; set; } = new();
}

/// <summary>
/// A design issue found in the report.
/// </summary>
public class ReportDesignIssue
{
    public string Category { get; set; } = string.Empty;
    public string Severity { get; set; } = "Medium";
    public string Description { get; set; } = string.Empty;
    public string? PageName { get; set; }
    public string? Recommendation { get; set; }
}

/// <summary>
/// Filter analysis for the entire report.
/// </summary>
public class ReportFilterAnalysis
{
    /// <summary>
    /// Report-level filters (applied to all pages).
    /// </summary>
    public List<ReportFilterInfo> ReportFilters { get; set; } = new();
    
    /// <summary>
    /// Summary of page-level filters by page.
    /// </summary>
    public Dictionary<string, int> PageFilterCounts { get; set; } = new();
    
    /// <summary>
    /// Slicer visuals in the report.
    /// </summary>
    public List<SlicerInfo> Slicers { get; set; } = new();
    
    /// <summary>
    /// Filter cascade analysis - which filters affect which visuals.
    /// </summary>
    public List<FilterCascadeInfo> FilterCascade { get; set; } = new();
    
    /// <summary>
    /// Most filtered entities (tables/columns).
    /// </summary>
    public Dictionary<string, int> MostFilteredEntities { get; set; } = new();
}

/// <summary>
/// Information about a filter.
/// </summary>
public class ReportFilterInfo
{
    /// <summary>
    /// Filter scope: Report, Page, or Visual.
    /// </summary>
    public string Scope { get; set; } = string.Empty;
    
    /// <summary>
    /// Table name the filter is on.
    /// </summary>
    public string Table { get; set; } = string.Empty;
    
    /// <summary>
    /// Column or measure name.
    /// </summary>
    public string Field { get; set; } = string.Empty;
    
    /// <summary>
    /// Full reference (Table[Field]).
    /// </summary>
    public string FullReference { get; set; } = string.Empty;
    
    /// <summary>
    /// Whether this is a measure filter.
    /// </summary>
    public bool IsMeasure { get; set; }
    
    /// <summary>
    /// Page name (for page-level filters).
    /// </summary>
    public string? PageName { get; set; }
    
    /// <summary>
    /// Visual ID (for visual-level filters).
    /// </summary>
    public string? VisualId { get; set; }
}

/// <summary>
/// Information about a slicer visual.
/// </summary>
public class SlicerInfo
{
    public string PageName { get; set; } = string.Empty;
    public string VisualId { get; set; } = string.Empty;
    public string Table { get; set; } = string.Empty;
    public string Field { get; set; } = string.Empty;
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
}

/// <summary>
/// Filter cascade information showing how filters propagate.
/// </summary>
public class FilterCascadeInfo
{
    public string FilterSource { get; set; } = string.Empty;
    public string FilterField { get; set; } = string.Empty;
    public int AffectedVisuals { get; set; }
    public int AffectedPages { get; set; }
}

/// <summary>
/// Canvas layout analysis with design quality metrics.
/// </summary>
public class CanvasLayoutAnalysis
{
    /// <summary>
    /// Whether canvas analysis was performed.
    /// </summary>
    public bool IsAvailable { get; set; }
    
    /// <summary>
    /// Overall design score (0-100).
    /// </summary>
    public int OverallScore { get; set; }
    
    /// <summary>
    /// Score breakdown by category.
    /// </summary>
    public CanvasScoreBreakdown ScoreBreakdown { get; set; } = new();
    
    /// <summary>
    /// Total number of overlapping visual pairs detected.
    /// </summary>
    public int TotalOverlaps { get; set; }
    
    /// <summary>
    /// Design issues detected across all pages.
    /// </summary>
    public List<CanvasDesignIssue> Issues { get; set; } = new();
    
    /// <summary>
    /// Design recommendations.
    /// </summary>
    public List<string> Recommendations { get; set; } = new();
    
    /// <summary>
    /// Per-page canvas details including ASCII representation.
    /// </summary>
    public List<PageCanvasDetail> PageDetails { get; set; } = new();
}

/// <summary>
/// Canvas design score breakdown.
/// </summary>
public class CanvasScoreBreakdown
{
    /// <summary>
    /// Density score - how well visual density matches optimal (0-100).
    /// </summary>
    public int Density { get; set; }
    
    /// <summary>
    /// Alignment score - how well visuals align to grid (0-100).
    /// </summary>
    public int Alignment { get; set; }
    
    /// <summary>
    /// Balance score - visual weight distribution (0-100).
    /// </summary>
    public int Balance { get; set; }
}

/// <summary>
/// Canvas design issue.
/// </summary>
public class CanvasDesignIssue
{
    /// <summary>
    /// Issue severity: low, medium, high.
    /// </summary>
    public string Severity { get; set; } = "medium";
    
    /// <summary>
    /// Page where issue was detected.
    /// </summary>
    public string? PageName { get; set; }
    
    /// <summary>
    /// Issue description.
    /// </summary>
    public string Issue { get; set; } = string.Empty;
}

/// <summary>
/// Per-page canvas detail with layout metrics.
/// </summary>
public class PageCanvasDetail
{
    public string PageName { get; set; } = string.Empty;
    public int Ordinal { get; set; }
    public int DesignScore { get; set; }
    public List<string> DesignNotes { get; set; } = new();
    public List<VisualOverlapPair> Overlaps { get; set; } = new();
    
    /// <summary>
    /// ASCII art representation of the page layout (when available).
    /// </summary>
    public string? AsciiCanvas { get; set; }
}

/// <summary>
/// Pair of overlapping visuals.
/// </summary>
public class VisualOverlapPair
{
    public int Visual1Index { get; set; }
    public int Visual2Index { get; set; }
    public string Visual1Type { get; set; } = string.Empty;
    public string Visual2Type { get; set; } = string.Empty;
    public double OverlapArea { get; set; }
}

