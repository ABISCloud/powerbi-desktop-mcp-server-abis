using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PbiMcpServer.Models.Analysis;

/// <summary>
/// Comprehensive unused items analysis result with clustering and effort estimation.
/// </summary>
public sealed class UnusedAnalysisResult
{
    public string AnalysisId { get; init; } = Guid.NewGuid().ToString("N");
    public string? WorkspaceId { get; init; }
    public string? GraphId { get; init; }
    public DateTime AnalyzedAt { get; init; } = DateTime.UtcNow;
    
    public string ValidationLevel { get; init; } = "four_way";
    public bool VisualsChecked { get; init; }
    public bool FkProtection { get; init; }

    public UnusedAnalysisSummary Summary { get; init; } = new();
    public UnusedItemsClusters Clusters { get; init; } = new();
    public ManualEffortEstimate EffortEstimate { get; init; } = new();
}

public sealed class UnusedAnalysisSummary
{
    public int TotalTables { get; init; }
    public int TotalColumns { get; init; }
    public int TotalMeasures { get; init; }
    public int UnusedTables { get; init; }
    public int UnusedColumns { get; init; }
    public int UnusedMeasures { get; init; }
    public int UsedTables { get; init; }
    public int UsedColumns { get; init; }
    public int UsedMeasures { get; init; }
    
    public double UnusedTablesPercent => TotalTables > 0 ? Math.Round((double)UnusedTables / TotalTables * 100, 1) : 0;
    public double UnusedColumnsPercent => TotalColumns > 0 ? Math.Round((double)UnusedColumns / TotalColumns * 100, 1) : 0;
    public double UnusedMeasuresPercent => TotalMeasures > 0 ? Math.Round((double)UnusedMeasures / TotalMeasures * 100, 1) : 0;
}

public sealed class UnusedItemsClusters
{
    public IReadOnlyList<UnusedItemInfo> UnusedTables { get; init; } = Array.Empty<UnusedItemInfo>();
    public IReadOnlyList<UnusedItemInfo> UnusedColumns { get; init; } = Array.Empty<UnusedItemInfo>();
    public IReadOnlyList<UnusedItemInfo> UnusedMeasures { get; init; } = Array.Empty<UnusedItemInfo>();
    public IReadOnlyList<UsedItemInfo> UsedTables { get; init; } = Array.Empty<UsedItemInfo>();
    public IReadOnlyList<UsedItemInfo> UsedColumns { get; init; } = Array.Empty<UsedItemInfo>();
    public IReadOnlyList<UsedItemInfo> UsedMeasures { get; init; } = Array.Empty<UsedItemInfo>();
}

public sealed class UnusedItemInfo
{
    public required string Name { get; init; }
    public string? ParentTable { get; init; }
    public string Category { get; init; } = "Unknown";  // Table, Column, Measure
    public double CleanupEffortHours { get; init; } = 0.15;
}

public sealed class UsedItemInfo
{
    public required string Name { get; init; }
    public string? ParentTable { get; init; }
    public string Category { get; init; } = "Unknown";
    public double ReviewEffortHours { get; init; } = 0.15;
}

public sealed class ManualEffortEstimate
{
    public double TotalHours { get; init; }
    public double TablesHours { get; init; }
    public double ColumnsHours { get; init; }
    public double MeasuresHours { get; init; }
    public double HoursPerItem { get; init; } = 0.15;
    
    public string Formula => $"({TablesHours / HoursPerItem:F0} tables + {ColumnsHours / HoursPerItem:F0} columns + {MeasuresHours / HoursPerItem:F0} measures) × {HoursPerItem} hours";
}

public sealed class PersistedUnusedAnalysis
{
    public string WorkspaceId { get; init; } = string.Empty;
    public string? GraphId { get; init; }
    public DateTime SavedAt { get; init; } = DateTime.UtcNow;

    [JsonPropertyName("unusedAnalysis")]
    public required UnusedAnalysisResult Analysis { get; init; }
}














