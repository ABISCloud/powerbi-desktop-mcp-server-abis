using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Extracts usage context from report page analysis showing how entities are used
/// in visuals, pages, and reports with detailed usage patterns.
/// </summary>
public class UsageContextExtractor
{
    /// <summary>
    /// Extract usage context for a table using AnalysisContext and UnusedAnalysis JSON slices.
    /// </summary>
    public UsageContext ExtractUsageContext(string tableName, JsonNode? analysisContext, JsonNode? unusedAnalysis)
    {
        var usage = new UsageContext();

        MarkUnusedTable(tableName, unusedAnalysis, usage);
        PopulateReportSummaryUsage(analysisContext, usage);

        return usage;
    }

    /// <summary>
    /// Extract usage context for a column using AnalysisContext and UnusedAnalysis.
    /// </summary>
    public UsageContext ExtractColumnUsageContext(string tableName, string columnName, JsonNode? analysisContext, JsonNode? unusedAnalysis)
    {
        var usage = new UsageContext();

        MarkUnusedColumn(tableName, columnName, unusedAnalysis, usage);
        PopulateReportSummaryUsage(analysisContext, usage);

        return usage;
    }

    /// <summary>
    /// Extract usage context for a measure using AnalysisContext and UnusedAnalysis.
    /// </summary>
    public UsageContext ExtractMeasureUsageContext(string tableName, string measureName, JsonNode? analysisContext, JsonNode? unusedAnalysis)
    {
        var usage = new UsageContext();

        MarkUnusedMeasure(tableName, measureName, unusedAnalysis, usage);
        PopulateReportSummaryUsage(analysisContext, usage);

        return usage;
    }

    /// <summary>
    /// Extracts usage context for a table from report analysis.
    /// </summary>
    public UsageContext ExtractUsageContext(string tableName, ReportPageAnalysisResult? reportAnalysis)
    {
        var usage = new UsageContext();
        
        if (reportAnalysis == null || !reportAnalysis.DataAvailable)
        {
            return usage;
        }
        
        // Check if table is used in entity usage summary
        var isUsed = reportAnalysis.EntityUsage?.TablesUsed?.Contains(tableName, StringComparer.OrdinalIgnoreCase) == true;
        
        if (!isUsed)
        {
            return usage;
        }
        
        // Use entity heat map counts to avoid emitting noisy global page lists
        var visualsUsingTable = 0;
        if (reportAnalysis.EntityUsage?.EntityHeatMap?.TryGetValue(tableName, out var count) == true)
        {
            visualsUsingTable = count;
        }
        
        if (visualsUsingTable > 0)
        {
            usage.VisualsUsingEntity.Add(new VisualUsage
            {
                VisualType = "visual",
                PageName = "report",
                EntityCount = visualsUsingTable
            });
        }
        
        // Identify concise usage patterns (table-specific only)
        usage.CommonPatterns = IdentifyUsagePatterns(usage.VisualsUsingEntity);
        
        return usage;
    }
    
    /// <summary>
    /// Extracts usage context for a column from report analysis.
    /// </summary>
    public UsageContext ExtractColumnUsageContext(string tableName, string columnName, ReportPageAnalysisResult? reportAnalysis)
    {
        var usage = new UsageContext();
        
        if (reportAnalysis == null || !reportAnalysis.DataAvailable)
        {
            return usage;
        }
        
        var fullName = $"{tableName}.{columnName}";
        
        // Check if column is in entity usage
        var columnUsage = reportAnalysis.EntityUsage?.ColumnsUsed?
            .FirstOrDefault(c => c.FullName.Equals(fullName, StringComparison.OrdinalIgnoreCase) ||
                               (c.Table.Equals(tableName, StringComparison.OrdinalIgnoreCase) && 
                                c.Column.Equals(columnName, StringComparison.OrdinalIgnoreCase)));
        
        if (columnUsage == null)
        {
            return usage;
        }
        
        var visualsUsingColumn = columnUsage.VisualsUsing ?? 0;
        if (visualsUsingColumn > 0)
        {
            usage.VisualsUsingEntity.Add(new VisualUsage
            {
                VisualType = "visual",
                PageName = "report",
                EntityCount = visualsUsingColumn
            });
        }
        
        usage.CommonPatterns = IdentifyUsagePatterns(usage.VisualsUsingEntity);
        
        return usage;
    }
    
    /// <summary>
    /// Extracts usage context for a measure from report analysis.
    /// </summary>
    public UsageContext ExtractMeasureUsageContext(string tableName, string measureName, ReportPageAnalysisResult? reportAnalysis)
    {
        var usage = new UsageContext();
        
        if (reportAnalysis == null || !reportAnalysis.DataAvailable)
        {
            return usage;
        }
        
        // Check if measure is in entity usage
        var measureUsage = reportAnalysis.EntityUsage?.MeasuresUsed?
            .FirstOrDefault(m => m.Name.Equals(measureName, StringComparison.OrdinalIgnoreCase) &&
                               m.Table.Equals(tableName, StringComparison.OrdinalIgnoreCase));
        
        if (measureUsage == null)
        {
            return usage;
        }
        
        var visualsUsingMeasure = measureUsage.VisualsUsing ?? 0;
        if (visualsUsingMeasure > 0)
        {
            usage.VisualsUsingEntity.Add(new VisualUsage
            {
                VisualType = "visual",
                PageName = "report",
                EntityCount = visualsUsingMeasure
            });
        }
        
        usage.CommonPatterns = IdentifyUsagePatterns(usage.VisualsUsingEntity);
        
        return usage;
    }
    
    /// <summary>
    /// Identifies common usage patterns from visual usage data.
    /// Returns concise, unique patterns - avoids verbose boilerplate.
    /// </summary>
    private List<string> IdentifyUsagePatterns(List<VisualUsage> visualUsages)
    {
        if (visualUsages.Count == 0)
            return new List<string>();
        
        // Summarize only by visual type counts (table-specific), no generic/global boilerplate
        return visualUsages
            .GroupBy(v => v.VisualType, StringComparer.OrdinalIgnoreCase)
            .Select(g => $"{g.Count()} {HumanizeVisualType(g.Key)}")
            .Take(3)
            .ToList();
    }
    
    /// <summary>
    /// Converts technical visual type names to human-readable format.
    /// </summary>
    private string HumanizeVisualType(string visualType)
    {
        return visualType switch
        {
            "card" => "KPI cards",
            "clusteredColumnChart" => "column charts",
            "clusteredBarChart" => "bar charts",
            "lineChart" => "line charts",
            "pieChart" => "pie charts",
            "donutChart" => "donut charts",
            "table" => "tables",
            "matrix" => "matrices",
            "slicer" => "slicers",
            "map" => "maps",
            "gauge" => "gauges",
            "kpi" => "KPI visuals",
            _ => visualType.ToLower() + "s"
        };
    }

    private static void PopulateReportSummaryUsage(JsonNode? analysisContext, UsageContext usage)
    {
        if (analysisContext == null) return;
        var summary = analysisContext["reportPageAnalysis"]?["summary"];
        if (summary == null) return;

        usage.TotalVisuals = summary["totalVisuals"]?.GetValue<int?>() ?? 0;
        usage.SlicerCount = summary["slicerCount"]?.GetValue<int?>() ?? 0;

        if (usage.TotalVisuals > 0)
        {
            usage.CommonPatterns.Add($"Report contains {usage.TotalVisuals} visuals");
        }

        if (usage.SlicerCount > 0)
        {
            usage.CommonPatterns.Add($"{usage.SlicerCount} slicers available for filtering");
        }
    }

    private static void MarkUnusedTable(string tableName, JsonNode? unusedAnalysis, UsageContext usage)
    {
        var unusedTables = unusedAnalysis?["unusedAnalysis"]?["clusters"]?["unusedTables"] as JsonArray;
        if (unusedTables == null) return;

        var isUnused = unusedTables.Any(node =>
            node?["name"]?.GetValue<string>()?.Equals(tableName, StringComparison.OrdinalIgnoreCase) == true);

        if (isUnused)
        {
            usage.IsOrphaned = true;
            usage.OrphanReasons.Add("Flagged as unused (unused analysis)");
        }
    }

    private static void MarkUnusedColumn(string tableName, string columnName, JsonNode? unusedAnalysis, UsageContext usage)
    {
        var unusedColumns = unusedAnalysis?["unusedAnalysis"]?["clusters"]?["unusedColumns"] as JsonArray;
        if (unusedColumns == null) return;

        var fullName = $"{columnName} ({tableName})";
        var isUnused = unusedColumns.Any(node =>
            node?["name"]?.GetValue<string>()?.Equals(fullName, StringComparison.OrdinalIgnoreCase) == true);

        if (isUnused)
        {
            usage.IsOrphaned = true;
            usage.OrphanReasons.Add("Flagged as unused (unused analysis)");
        }
    }

    private static void MarkUnusedMeasure(string tableName, string measureName, JsonNode? unusedAnalysis, UsageContext usage)
    {
        var unusedMeasures = unusedAnalysis?["unusedAnalysis"]?["clusters"]?["unusedMeasures"] as JsonArray;
        if (unusedMeasures == null) return;

        var fullName = $"{measureName} ({tableName})";
        var isUnused = unusedMeasures.Any(node =>
            node?["name"]?.GetValue<string>()?.Equals(fullName, StringComparison.OrdinalIgnoreCase) == true);

        if (isUnused)
        {
            usage.IsOrphaned = true;
            usage.OrphanReasons.Add("Flagged as unused (unused analysis)");
        }
    }
}

