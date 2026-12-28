using System;
using System.Text.Json.Serialization;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Models.Analysis;

public sealed class CodeQualityAnalysisResult
{
    public string AnalysisId { get; init; } = Guid.NewGuid().ToString("N");
    public string? WorkspaceId { get; init; }
    public string? GraphId { get; init; }
    public DateTime AnalyzedAt { get; init; } = DateTime.UtcNow;

    public CodeQualityScope Scope { get; init; } = new();
    public CodeQualitySummary Summary { get; init; } = new();
    public IReadOnlyList<MeasureQualityAnalysis> Measures { get; init; } = Array.Empty<MeasureQualityAnalysis>();
    public IReadOnlyList<TableQualityAnalysis> Tables { get; init; } = Array.Empty<TableQualityAnalysis>();
    
    // Clustered by usage status
    public CodeQualityClusters Clusters { get; init; } = new();
    
    public VertiPaqStatsSummary? VertiPaqSummary { get; init; }
    public TokenUsageSummary? TokenUsage { get; init; }
}

public sealed class CodeQualityScope
{
    public int TablesAnalyzed { get; init; }
    public int MeasuresAnalyzed { get; init; }
    public int TotalTables { get; init; }
    public int TotalMeasures { get; init; }
}

public sealed class CodeQualitySummary
{
    public double? OverallMaintainabilityScore { get; init; }
    public double? OverallPerformanceRating { get; init; }
    public int BestPracticesViolations { get; init; }
    public int HighPriorityIssues { get; init; }
}

public sealed class MeasureQualityAnalysis
{
    public required string MeasureName { get; init; }
    public required string TableName { get; init; }
    public bool IsUsed { get; init; }
    public double ImpactScore { get; init; }  // 0-10 scale: usage impact on reports
    public BestPracticesIssues BestPractices { get; init; } = new();
    public MaintainabilityScore Maintainability { get; init; } = MaintainabilityScore.NotAvailable("Maintainability score not computed.");
    public PerformanceRating Performance { get; init; } = PerformanceRating.NotAvailable("Performance rating not computed.");
    public DaxMeasureComplexity? DaxComplexity { get; init; }
}

public sealed class TableQualityAnalysis
{
    public required string TableName { get; init; }
    public bool IsUsed { get; init; }
    public string? Classification { get; init; }  // Fact, Dimension, Bridge, Date, Parameter, Configuration, Staging, Archive, Unknown
    public double ImpactScore { get; init; }  // 0-10 scale: based on size, usage, and relationships
    public BestPracticesIssues BestPractices { get; init; } = new();
    public MaintainabilityScore Maintainability { get; init; } = MaintainabilityScore.NotAvailable("Maintainability score not computed.");
    public PerformanceRating Performance { get; init; } = PerformanceRating.NotAvailable("Performance rating not computed.");
    public VertiPaqStats? VertiPaqStats { get; init; }
}

public sealed class BestPracticesIssues
{
    public IReadOnlyList<string> Violations { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
}

public sealed class MaintainabilityScore
{
    public double? Score { get; init; }
    public string Level { get; init; } = "NotAvailable";
    public MaintainabilityFactors Factors { get; init; } = new();
    public string? Reason { get; init; }

    public static MaintainabilityScore NotAvailable(string reason) => new()
    {
        Score = null,
        Level = "NotAvailable",
        Reason = reason
    };
}

public sealed class MaintainabilityFactors
{
    public double? Complexity { get; init; }
    public double? Readability { get; init; }
    public double? Documentation { get; init; }
    public double? Dependencies { get; init; }
}

public sealed class PerformanceRating
{
    public double? Rating { get; init; }
    public string Level { get; init; } = "NotAvailable";
    public IReadOnlyList<string> Patterns { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> OptimizationOpportunities { get; init; } = Array.Empty<string>();
    public string? Reason { get; init; }

    public static PerformanceRating NotAvailable(string reason) => new()
    {
        Rating = null,
        Level = "NotAvailable",
        Reason = reason
    };
}

public sealed class VertiPaqStats
{
    public long RowCount { get; init; }
    public double SizeKb { get; init; }
    public double DictionarySizeMb { get; init; }
    public double? CompressionRatio { get; init; }
}

public sealed class VertiPaqStatsSummary
{
    public double TotalModelSizeMb { get; init; }
    public int TotalTables { get; init; }
    public int TotalColumns { get; init; }
    public long TotalRows { get; init; }
    public double? AverageCompressionRatio { get; init; }
}

public sealed class TokenUsageSummary
{
    public int? InputTokens { get; init; }
    public int? OutputTokens { get; init; }
    public int? TotalTokens { get; init; }
}

/// <summary>
/// Clusters assets by usage status (used/unused) for easy filtering and analysis
/// </summary>
public sealed class CodeQualityClusters
{
    public IReadOnlyList<MeasureQualityAnalysis> UsedMeasures { get; init; } = Array.Empty<MeasureQualityAnalysis>();
    public IReadOnlyList<MeasureQualityAnalysis> UnusedMeasures { get; init; } = Array.Empty<MeasureQualityAnalysis>();
    public IReadOnlyList<TableQualityAnalysis> UsedTables { get; init; } = Array.Empty<TableQualityAnalysis>();
    public IReadOnlyList<TableQualityAnalysis> UnusedTables { get; init; } = Array.Empty<TableQualityAnalysis>();
    
    public int UsedMeasuresCount => UsedMeasures.Count;
    public int UnusedMeasuresCount => UnusedMeasures.Count;
    public int UsedTablesCount => UsedTables.Count;
    public int UnusedTablesCount => UnusedTables.Count;
}

public sealed class PersistedCodeQuality
{
    public string WorkspaceId { get; init; } = string.Empty;
    public string? GraphId { get; init; }
    public DateTime SavedAt { get; init; } = DateTime.UtcNow;

    [JsonPropertyName("codeQualityAnalysis")]
    public required CodeQualityAnalysisResult Analysis { get; init; }
}

