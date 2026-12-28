namespace PbiMcpServer.Models.Analysis;

/// <summary>
/// Complete grain analysis for all tables - agent-consumable output.
/// </summary>
public class GrainAnalysisResult
{
    public bool Success { get; set; }
    public int TotalTables { get; set; }
    public int TablesWithIssues { get; set; }
    public List<TableGrainProfile> Tables { get; set; } = new();
    public List<GrainIssue> Issues { get; set; } = new();
    public List<GrainOptimization> Optimizations { get; set; } = new();
}

/// <summary>
/// Grain profile for one table - all columns sorted by DistinctCount descending.
/// </summary>
public class TableGrainProfile
{
    public string TableName { get; set; } = string.Empty;
    public long RowCount { get; set; }
    public int ColumnCount { get; set; }
    public List<ColumnCardinality> Columns { get; set; } = new();
    public GrainSummary Grain { get; set; } = new();
    public string CurrentClassification { get; set; } = string.Empty;
    public string SuggestedClassification { get; set; } = string.Empty;
}

/// <summary>
/// Cardinality for a single column.
/// </summary>
public class ColumnCardinality
{
    public string ColumnName { get; set; } = string.Empty;
    public long DistinctCount { get; set; }
    public double CardinalityRatio { get; set; }
    public string CardinalityPercent { get; set; } = string.Empty;
    public int Rank { get; set; }
    public bool IsUniqueKey { get; set; }
    public bool IsForeignKey { get; set; }
    public string GrainRole { get; set; } = string.Empty;
}

/// <summary>
/// Derived grain summary for a table.
/// </summary>
public class GrainSummary
{
    public List<string> GrainColumns { get; set; } = new();
    public double MaxCardinality { get; set; }
    public bool HasUniqueGrain { get; set; }
    public List<string> SlicerCandidates { get; set; } = new();
}

/// <summary>
/// Detected issue from grain analysis.
/// </summary>
public class GrainIssue
{
    public string TableName { get; set; } = string.Empty;
    public string IssueType { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Suggestion { get; set; } = string.Empty;
    public string CurrentClassification { get; set; } = string.Empty;
    public string SuggestedClassification { get; set; } = string.Empty;
}

/// <summary>
/// Grain optimization suggestion for an agent to act on.
/// </summary>
public class GrainOptimization
{
    public string Type { get; set; } = string.Empty;
    public string FactTable { get; set; } = string.Empty;
    public string FactColumn { get; set; } = string.Empty;
    public long FactColumnCardinality { get; set; }
    public List<string> CurrentPath { get; set; } = new();
    public string SuggestedTarget { get; set; } = string.Empty;
    public long SuggestedTargetCardinality { get; set; }
    public string RowReduction { get; set; } = string.Empty;
    public string Suggestion { get; set; } = string.Empty;
    public OptimizationImpact EstimatedImpact { get; set; } = new();
}

public class OptimizationImpact
{
    public string MemorySavings { get; set; } = string.Empty;
    public string QuerySpeedImprovement { get; set; } = string.Empty;
}

/// <summary>
/// Result of a DAX cardinality query.
/// </summary>
public class TableCardinalityResult
{
    public string TableName { get; set; } = string.Empty;
    public long RowCount { get; set; }
    public Dictionary<string, long> ColumnDistinctCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
