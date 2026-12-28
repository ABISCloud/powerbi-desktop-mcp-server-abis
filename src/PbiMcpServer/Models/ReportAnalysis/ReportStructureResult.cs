using System.Collections.Generic;

namespace PbiMcpServer.Models.ReportAnalysis;

/// <summary>
/// Result for action: "structure" - returns report pages and visuals structure.
/// Consolidates functionality from list_reports, list_report_pages, list_visuals, list_visuals_detailed.
/// </summary>
public class ReportStructureResult
{
    public string Report { get; set; } = "current";
    public string ReportId { get; set; } = string.Empty;
    public int PageCount { get; set; }
    public int TotalVisuals { get; set; }
    public int UniqueEntities { get; set; }
    public int UniqueQueryReferences { get; set; }
    public List<PageStructure> Pages { get; set; } = new();
    public Dictionary<string, int> VisualTypeSummary { get; set; } = new();
    public List<EntityUsageInfo> EntityUsage { get; set; } = new();
    public string Note { get; set; } = string.Empty;
}

public class PageStructure
{
    public string PageId { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int Ordinal { get; set; }
    public PageDimensions Dimensions { get; set; } = new();
    public int DisplayOption { get; set; }
    public int VisualCount { get; set; }
    public List<VisualStructure> Visuals { get; set; } = new();
    public Dictionary<string, int> VisualTypes { get; set; } = new();
}

public class PageDimensions
{
    public int Width { get; set; }
    public int Height { get; set; }
}

public class VisualStructure
{
    public string Id { get; set; } = string.Empty;
    public int Index { get; set; }
    public string Type { get; set; } = string.Empty;
    public VisualPosition Position { get; set; } = new();
    public VisualSize Size { get; set; } = new();
    public int ZIndex { get; set; }
    public int FilterCount { get; set; }
    public List<int> EntityIndices { get; set; } = new();
    public List<int> QueryRefIndices { get; set; } = new();
}

public class VisualPosition
{
    public double X { get; set; }
    public double Y { get; set; }
}

public class VisualSize
{
    public double Width { get; set; }
    public double Height { get; set; }
}

public class EntityUsageInfo
{
    public string Entity { get; set; } = string.Empty;
    public int VisualCount { get; set; }
}

