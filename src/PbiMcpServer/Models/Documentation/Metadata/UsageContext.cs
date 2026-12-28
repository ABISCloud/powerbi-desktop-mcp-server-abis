using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Metadata;

/// <summary>
/// Usage context extracted from report analysis showing how an entity is used
/// in visuals, pages, and reports.
/// </summary>
public class UsageContext
{
    /// <summary>
    /// List of visuals using this entity with details about visual type and page.
    /// </summary>
    public List<VisualUsage> VisualsUsingEntity { get; set; } = new();
    
    /// <summary>
    /// List of page names where this entity is used (with visual count).
    /// </summary>
    public List<string> PagesUsingEntity { get; set; } = new();
    
    /// <summary>
    /// Common usage patterns identified (e.g., "primarily in KPI cards", "trend analysis").
    /// </summary>
    public List<string> CommonPatterns { get; set; } = new();
    
    /// <summary>
    /// Whether this entity is actively used in reports.
    /// </summary>
    public bool IsUsed => VisualsUsingEntity.Count > 0 || TotalVisuals > 0;

    /// <summary>
    /// Total visuals referencing the entity (from reportPageAnalysis summary).
    /// </summary>
    public int TotalVisuals { get; set; }

    /// <summary>
    /// Total slicers referencing the entity (from reportPageAnalysis summary).
    /// </summary>
    public int SlicerCount { get; set; }

    /// <summary>
    /// Table/column/measure usage counts.
    /// </summary>
    public Dictionary<string, int> TablesUsedCounts { get; set; } = new();
    public Dictionary<string, int> ColumnsUsedCounts { get; set; } = new();
    public Dictionary<string, int> MeasuresUsedCounts { get; set; } = new();

    /// <summary>
    /// Flag when the entity is considered orphaned/unused (from unused analysis).
    /// </summary>
    public bool IsOrphaned { get; set; }

    /// <summary>
    /// Reasons why the entity is flagged as unused.
    /// </summary>
    public List<string> OrphanReasons { get; set; } = new();
}

/// <summary>
/// Details about a specific visual using an entity.
/// </summary>
public class VisualUsage
{
    /// <summary>
    /// Type of visual (e.g., "card", "clusteredColumnChart", "table").
    /// </summary>
    public string VisualType { get; set; } = string.Empty;
    
    /// <summary>
    /// Page name where this visual is located.
    /// </summary>
    public string PageName { get; set; } = string.Empty;
    
    /// <summary>
    /// Number of entities (tables/columns/measures) used by this visual.
    /// </summary>
    public int EntityCount { get; set; }
}

