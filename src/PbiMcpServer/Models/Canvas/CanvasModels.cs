namespace PbiMcpServer.Models.Canvas;

/// <summary>
/// Result from analyze_report_canvas tool.
/// Contains visual canvas data, design analysis, and filter architecture.
/// </summary>
public sealed class CanvasAnalysisResult
{
    /// <summary>
    /// Whether analysis was successful.
    /// </summary>
    public bool Success { get; init; }
    
    /// <summary>
    /// Error message if analysis failed.
    /// </summary>
    public string? Error { get; init; }
    
    /// <summary>
    /// Report name or identifier.
    /// </summary>
    public string ReportName { get; init; } = string.Empty;
    
    /// <summary>
    /// Total number of pages in the report.
    /// </summary>
    public int PageCount { get; init; }
    
    /// <summary>
    /// Canvas data for each analyzed page.
    /// </summary>
    public List<PageCanvasResult> Pages { get; init; } = new();
    
    /// <summary>
    /// Overall design overview across all pages.
    /// </summary>
    public DesignOverview? DesignOverview { get; init; }
    
    /// <summary>
    /// Filter architecture across the report.
    /// </summary>
    public FilterArchitecture? FilterArchitecture { get; init; }
}

/// <summary>
/// Canvas data for a single report page.
/// </summary>
public sealed record PageCanvasResult
{
    /// <summary>
    /// Page ID (internal identifier).
    /// </summary>
    public string PageId { get; init; } = string.Empty;
    
    /// <summary>
    /// Display name of the page.
    /// </summary>
    public string PageName { get; init; } = string.Empty;
    
    /// <summary>
    /// Page ordinal (position in report).
    /// </summary>
    public int Ordinal { get; init; }
    
    /// <summary>
    /// Page dimensions in pixels.
    /// </summary>
    public PageDimensions Dimensions { get; init; } = new();
    
    /// <summary>
    /// Display option (FitToWidth, FitToPage, etc.).
    /// </summary>
    public string DisplayOption { get; init; } = string.Empty;
    
    /// <summary>
    /// All visuals on this page with their canvas positions.
    /// </summary>
    public List<VisualCanvasItem> Visuals { get; init; } = new();
    
    /// <summary>
    /// Pairs of visuals that overlap.
    /// </summary>
    public List<OverlapPair> Overlaps { get; init; } = new();
    
    /// <summary>
    /// Design score for this page (0-100).
    /// </summary>
    public int DesignScore { get; init; }
    
    /// <summary>
    /// Score breakdown showing how each criterion contributes to the total.
    /// </summary>
    public PageScoreBreakdown ScoreBreakdown { get; init; } = new();
    
    /// <summary>
    /// Design notes and recommendations for this page.
    /// </summary>
    public List<string> DesignNotes { get; init; } = new();
    
    /// <summary>
    /// ASCII art representation of the page (when format=ascii).
    /// </summary>
    public string? Ascii { get; init; }
    
    /// <summary>
    /// Number of slicers on this page.
    /// </summary>
    public int SlicerCount { get; init; }
    
    /// <summary>
    /// Filter counts by level.
    /// </summary>
    public FilterCounts FilterCounts { get; init; } = new();
}

/// <summary>
/// Page dimensions.
/// </summary>
public sealed class PageDimensions
{
    public int Width { get; init; }
    public int Height { get; init; }
    
    public override string ToString() => $"{Width}x{Height}";
}

/// <summary>
/// Visual canvas item with position and metadata.
/// </summary>
public sealed class VisualCanvasItem
{
    /// <summary>
    /// Visual index within the page.
    /// </summary>
    public int Index { get; init; }
    
    /// <summary>
    /// Visual type (slicer, card, lineChart, etc.).
    /// </summary>
    public string Type { get; init; } = string.Empty;
    
    /// <summary>
    /// X position (pixels from left).
    /// </summary>
    public double X { get; init; }
    
    /// <summary>
    /// Y position (pixels from top).
    /// </summary>
    public double Y { get; init; }
    
    /// <summary>
    /// Visual width in pixels.
    /// </summary>
    public double Width { get; init; }
    
    /// <summary>
    /// Visual height in pixels.
    /// </summary>
    public double Height { get; init; }
    
    /// <summary>
    /// Z-index (stacking order).
    /// </summary>
    public int ZIndex { get; init; }
    
    /// <summary>
    /// Number of other visuals this visual overlaps with.
    /// </summary>
    public int OverlapsCount { get; init; }
    
    /// <summary>
    /// Number of filters applied to this visual.
    /// </summary>
    public int FilterCount { get; init; }
    
    /// <summary>
    /// Abbreviated type label for ASCII display.
    /// </summary>
    public string TypeLabel { get; init; } = string.Empty;
}

/// <summary>
/// Pair of overlapping visuals.
/// </summary>
public sealed class OverlapPair
{
    public int Visual1Index { get; init; }
    public int Visual2Index { get; init; }
    public string Visual1Type { get; init; } = string.Empty;
    public string Visual2Type { get; init; } = string.Empty;
    public double OverlapArea { get; init; }
}

/// <summary>
/// Filter counts by level.
/// </summary>
public sealed class FilterCounts
{
    public int Report { get; init; }
    public int Page { get; init; }
    public int Visual { get; init; }
    public int Total => Report + Page + Visual;
}

/// <summary>
/// Overall design overview across all pages.
/// </summary>
public sealed class DesignOverview
{
    /// <summary>
    /// Overall design score (0-100).
    /// </summary>
    public int OverallScore { get; init; }
    
    /// <summary>
    /// Score breakdown by category.
    /// </summary>
    public DesignScoreBreakdown ScoreBreakdown { get; init; } = new();
    
    /// <summary>
    /// Design issues detected.
    /// </summary>
    public List<DesignIssue> Issues { get; init; } = new();
    
    /// <summary>
    /// Design recommendations.
    /// </summary>
    public List<string> Recommendations { get; init; } = new();
    
    /// <summary>
    /// Total visuals across all pages.
    /// </summary>
    public int TotalVisuals { get; init; }
    
    /// <summary>
    /// Total overlaps detected.
    /// </summary>
    public int TotalOverlaps { get; init; }
}

/// <summary>
/// Design score breakdown.
/// </summary>
public sealed class DesignScoreBreakdown
{
    /// <summary>
    /// Density score - how well visual density matches optimal (0-100).
    /// </summary>
    public int Density { get; init; }
    
    /// <summary>
    /// Alignment score - how well visuals align to grid (0-100).
    /// </summary>
    public int Alignment { get; init; }
    
    /// <summary>
    /// Balance score - visual weight distribution (0-100).
    /// </summary>
    public int Balance { get; init; }
}

/// <summary>
/// Detailed score breakdown for a single page showing how each criterion contributes.
/// </summary>
public sealed class PageScoreBreakdown
{
    /// <summary>
    /// Raw density score before weighting (0-100).
    /// </summary>
    public int DensityRaw { get; init; }
    
    /// <summary>
    /// Density contribution to final score (DensityRaw * 0.35).
    /// </summary>
    public double DensityContribution { get; init; }
    
    /// <summary>
    /// Density weight percentage (35%).
    /// </summary>
    public int DensityWeight { get; init; } = 35;
    
    /// <summary>
    /// Raw alignment score before weighting (0-100).
    /// </summary>
    public int AlignmentRaw { get; init; }
    
    /// <summary>
    /// Alignment contribution to final score (AlignmentRaw * 0.25).
    /// </summary>
    public double AlignmentContribution { get; init; }
    
    /// <summary>
    /// Alignment weight percentage (25%).
    /// </summary>
    public int AlignmentWeight { get; init; } = 25;
    
    /// <summary>
    /// Raw balance score before weighting (0-100).
    /// </summary>
    public int BalanceRaw { get; init; }
    
    /// <summary>
    /// Balance contribution to final score (BalanceRaw * 0.40).
    /// </summary>
    public double BalanceContribution { get; init; }
    
    /// <summary>
    /// Balance weight percentage (40%).
    /// </summary>
    public int BalanceWeight { get; init; } = 40;
    
    /// <summary>
    /// Base score before overlap penalty (sum of contributions).
    /// </summary>
    public int BaseScore { get; init; }
    
    /// <summary>
    /// Number of overlaps detected on the page.
    /// </summary>
    public int OverlapCount { get; init; }
    
    /// <summary>
    /// Overlap penalty applied to the score (capped at 40 points max).
    /// </summary>
    public int OverlapPenalty { get; init; }
    
    /// <summary>
    /// Final score after applying overlap penalty.
    /// </summary>
    public int FinalScore { get; init; }
    
    /// <summary>
    /// Visual coverage percentage (actual density).
    /// </summary>
    public double VisualCoveragePercent { get; init; }
}

/// <summary>
/// A design issue detected.
/// </summary>
public sealed class DesignIssue
{
    /// <summary>
    /// Issue severity: low, medium, high.
    /// </summary>
    public string Severity { get; init; } = "medium";
    
    /// <summary>
    /// Page where issue was detected.
    /// </summary>
    public string? PageName { get; init; }
    
    /// <summary>
    /// Issue description.
    /// </summary>
    public string Issue { get; init; } = string.Empty;
}

/// <summary>
/// Filter architecture across the report.
/// </summary>
public sealed class FilterArchitecture
{
    /// <summary>
    /// Report-level filters (apply to all pages).
    /// </summary>
    public List<FilterInfo> ReportFilters { get; init; } = new();
    
    /// <summary>
    /// Page-level filters by page name.
    /// </summary>
    public Dictionary<string, List<FilterInfo>> PageFilters { get; init; } = new();
    
    /// <summary>
    /// Slicer positions across the report.
    /// </summary>
    public List<SlicerMapItem> SlicerMap { get; init; } = new();
}

/// <summary>
/// Filter information.
/// </summary>
public sealed class FilterInfo
{
    public string Table { get; init; } = string.Empty;
    public string Column { get; init; } = string.Empty;
    public string Scope { get; init; } = string.Empty;
}

/// <summary>
/// Slicer position on the canvas.
/// </summary>
public sealed class SlicerMapItem
{
    public string Page { get; init; } = string.Empty;
    public int VisualIndex { get; init; }
    public string Column { get; init; } = string.Empty;
    public PositionInfo Position { get; init; } = new();
}

/// <summary>
/// Position information.
/// </summary>
public sealed class PositionInfo
{
    public double X { get; init; }
    public double Y { get; init; }
}

