using System;
using System.Linq;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Calculates informative scores for model entities based on report usage patterns.
/// Scoring formula:
/// - Score = (VisualCount * 8) + (PageCount * 5)
/// - Capped at 100
/// - Usage levels: Unused (0), Low (1-25), Medium (26-50), High (51-75), Critical (76-100)
/// </summary>
public class InformativeScoreCalculator
{
    private const int VisualWeight = 8;
    private const int PageWeight = 5;
    private const int MaxScore = 100;
    
    /// <summary>
    /// Calculates informative score for a table based on report usage.
    /// </summary>
    public InformativeScore CalculateTableScore(string tableName, ReportPageAnalysisResult? reportAnalysis)
    {
        if (reportAnalysis == null || !reportAnalysis.DataAvailable)
        {
            return new InformativeScore
            {
                Score = 0,
                VisualCount = 0,
                PageCount = 0,
                ReportCount = 0,
                IsHighPriority = false,
                UsageLevel = "Unknown"
            };
        }
        
        // Count pages where this table is used
        var pagesUsingTable = reportAnalysis.Pages?
            .Where(p => p.Visuals.Any(v => UsesTable(v, tableName, reportAnalysis)))
            .Count() ?? 0;
        
        // Count total visuals using this table (approximately - entity heat map if available)
        var visualCount = 0;
        if (reportAnalysis.EntityUsage?.TablesUsed != null && 
            reportAnalysis.EntityUsage.TablesUsed.Contains(tableName, StringComparer.OrdinalIgnoreCase))
        {
            // Try to get visual count from entity heat map
            if (reportAnalysis.EntityUsage.EntityHeatMap?.TryGetValue(tableName, out var count) == true)
            {
                visualCount = count;
            }
            else
            {
                // Fallback: count visuals across pages
                visualCount = reportAnalysis.Pages?
                    .Sum(p => p.Visuals.Count(v => UsesTable(v, tableName, reportAnalysis))) ?? 0;
            }
        }
        
        return CalculateScore(visualCount, pagesUsingTable, reportAnalysis != null ? 1 : 0);
    }
    
    /// <summary>
    /// Calculates informative score for a column based on report usage.
    /// </summary>
    public InformativeScore CalculateColumnScore(string tableName, string columnName, ReportPageAnalysisResult? reportAnalysis)
    {
        if (reportAnalysis == null || !reportAnalysis.DataAvailable)
        {
            return new InformativeScore { Score = 0, UsageLevel = "Unknown" };
        }
        
        var fullName = $"{tableName}.{columnName}";
        
        // Check if column is in entity usage
        var columnUsage = reportAnalysis.EntityUsage?.ColumnsUsed?
            .FirstOrDefault(c => c.FullName.Equals(fullName, StringComparison.OrdinalIgnoreCase) ||
                               (c.Table.Equals(tableName, StringComparison.OrdinalIgnoreCase) && 
                                c.Column.Equals(columnName, StringComparison.OrdinalIgnoreCase)));
        
        var visualCount = columnUsage?.VisualsUsing ?? 0;
        
        // Count pages using this column
        var pagesUsingColumn = reportAnalysis.Pages?
            .Where(p => p.Visuals.Any(v => UsesColumn(v, tableName, columnName)))
            .Count() ?? 0;
        
        return CalculateScore(visualCount, pagesUsingColumn, reportAnalysis != null ? 1 : 0);
    }
    
    /// <summary>
    /// Calculates informative score for a measure based on report usage.
    /// </summary>
    public InformativeScore CalculateMeasureScore(string tableName, string measureName, ReportPageAnalysisResult? reportAnalysis)
    {
        if (reportAnalysis == null || !reportAnalysis.DataAvailable)
        {
            return new InformativeScore { Score = 0, UsageLevel = "Unknown" };
        }
        
        // Check if measure is in entity usage
        var measureUsage = reportAnalysis.EntityUsage?.MeasuresUsed?
            .FirstOrDefault(m => m.Name.Equals(measureName, StringComparison.OrdinalIgnoreCase) &&
                               m.Table.Equals(tableName, StringComparison.OrdinalIgnoreCase));
        
        var visualCount = measureUsage?.VisualsUsing ?? 0;
        
        // Count pages using this measure
        var pagesUsingMeasure = reportAnalysis.Pages?
            .Where(p => p.Visuals.Any(v => UsesMeasure(v, tableName, measureName)))
            .Count() ?? 0;
        
        return CalculateScore(visualCount, pagesUsingMeasure, reportAnalysis != null ? 1 : 0);
    }
    
    /// <summary>
    /// Core scoring calculation logic.
    /// Formula: Score = (VisualCount * 8) + (PageCount * 5), capped at 100.
    /// </summary>
    private InformativeScore CalculateScore(int visualCount, int pageCount, int reportCount)
    {
        var score = Math.Min(MaxScore, (visualCount * VisualWeight) + (pageCount * PageWeight));
        
        return new InformativeScore
        {
            Score = score,
            VisualCount = visualCount,
            PageCount = pageCount,
            ReportCount = reportCount,
            IsHighPriority = score > 70,
            UsageLevel = DetermineUsageLevel(score)
        };
    }
    
    /// <summary>
    /// Determines usage level from score.
    /// </summary>
    private string DetermineUsageLevel(int score)
    {
        return score switch
        {
            0 => "Unused",
            >= 1 and <= 25 => "Low",
            >= 26 and <= 50 => "Medium",
            >= 51 and <= 75 => "High",
            >= 76 => "Critical",
            _ => "Unknown"
        };
    }
    
    /// <summary>
    /// Checks if a visual uses a specific table (heuristic - checks visual's entity count).
    /// </summary>
    private bool UsesTable(ReportVisualDetail visual, string tableName, ReportPageAnalysisResult reportAnalysis)
    {
        // Simple heuristic: if table is in entity usage for report, assume visual may use it
        // More accurate check would require parsing visual's DataRoles/Projections from TOON
        return reportAnalysis.EntityUsage?.TablesUsed?.Contains(tableName, StringComparer.OrdinalIgnoreCase) == true;
    }
    
    /// <summary>
    /// Checks if a visual uses a specific column (heuristic).
    /// </summary>
    private bool UsesColumn(ReportVisualDetail visual, string tableName, string columnName)
    {
        // Placeholder heuristic - actual implementation would need TOON visual binding details
        return visual.EntityCount > 0;
    }
    
    /// <summary>
    /// Checks if a visual uses a specific measure (heuristic).
    /// </summary>
    private bool UsesMeasure(ReportVisualDetail visual, string tableName, string measureName)
    {
        // Placeholder heuristic - actual implementation would need TOON visual binding details
        return visual.EntityCount > 0;
    }
}

