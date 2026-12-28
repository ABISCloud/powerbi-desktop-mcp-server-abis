using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Analysis;

namespace PbiMcpServer.Services.Analysis;

/// <summary>
/// Service for analyzing gaps in Power BI model documentation.
/// </summary>
public class ModelGapAnalysisService
{
    private readonly PriorityCalculator _priorityCalculator;
    
    public ModelGapAnalysisService(PriorityCalculator? priorityCalculator = null)
    {
        _priorityCalculator = priorityCalculator ?? new PriorityCalculator();
    }
    
    /// <summary>
    /// Analyze description gaps in the model.
    /// Returns fail-visible result (not null on failure).
    /// </summary>
    public AnalysisResult<DescriptionGapAnalysis> AnalyzeDescriptions(ModelMetadata metadata)
    {
        try
        {
            if (metadata == null)
            {
                return AnalysisResult<DescriptionGapAnalysis>.CreateFailure("Model metadata is null");
            }
            
            var businessTables = metadata.Tables
                .Where(t => !IsDateTable(t.Name))
                .ToList();
            
            var tablesWithDescriptions = businessTables
                .Where(t => !string.IsNullOrWhiteSpace(t.Description))
                .ToList();
            
            var tableCoveragePercentage = businessTables.Count > 0
                ? (double)tablesWithDescriptions.Count / businessTables.Count * 100
                : 0;
            
            // Calculate column coverage
            var allColumns = businessTables.SelectMany(t => t.Columns).ToList();
            var columnsWithDescriptions = allColumns
                .Where(c => !string.IsNullOrWhiteSpace(c.Description))
                .ToList();
            
            var columnCoveragePercentage = allColumns.Count > 0
                ? (double)columnsWithDescriptions.Count / allColumns.Count * 100
                : 0;
            
            // Get tables without descriptions with priorities
            var tablesWithoutDescriptions = businessTables
                .Where(t => string.IsNullOrWhiteSpace(t.Description))
                .Select(t =>
                {
                    var relationshipCount = metadata.Relationships.Count(r =>
                        r.FromTable == t.Name || r.ToTable == t.Name);
                    
                    var context = new TableAnalysisContext
                    {
                        TableName = t.Name,
                        ColumnCount = t.Columns.Count,
                        MeasureCount = t.Measures.Count,
                        RelationshipCount = relationshipCount,
                        IsReferencedInReports = false // TODO: Integrate with ABIS if available
                    };
                    
                    var priority = _priorityCalculator.CalculateTablePriority(context);
                    
                    return new TableGapInfo
                    {
                        TableName = t.Name,
                        ColumnCount = t.Columns.Count,
                        MeasureCount = t.Measures.Count,
                        RelationshipCount = relationshipCount,
                        Priority = priority.Score,
                        PriorityRationale = priority.Rationale
                    };
                })
                .OrderByDescending(t => t.Priority)
                .ToList();
            
            // Get columns without descriptions with priorities
            var columnsWithoutDescriptions = businessTables
                .SelectMany(t => t.Columns
                    .Where(c => string.IsNullOrWhiteSpace(c.Description))
                    .Select(c =>
                    {
                        var relationshipCount = metadata.Relationships.Count(r =>
                            (r.FromTable == t.Name && r.FromColumn == c.Name) ||
                            (r.ToTable == t.Name && r.ToColumn == c.Name));
                        
                        var context = new ColumnAnalysisContext
                        {
                            TableName = t.Name,
                            ColumnName = c.Name,
                            DataType = c.DataType,
                            IsKey = c.IsKey,
                            RelationshipCount = relationshipCount,
                            ReferencedInMeasureCount = 0 // TODO: Analyze measure expressions
                        };
                        
                        var priority = _priorityCalculator.CalculateColumnPriority(context);
                        
                        return new ColumnGapInfo
                        {
                            TableName = t.Name,
                            ColumnName = c.Name,
                            DataType = c.DataType,
                            IsKey = c.IsKey,
                            Priority = priority.Score,
                            PriorityRationale = priority.Rationale
                        };
                    }))
                .OrderByDescending(c => c.Priority)
                .ToList();
            
            var analysis = new DescriptionGapAnalysis
            {
                TableCoveragePercentage = tableCoveragePercentage,
                ColumnCoveragePercentage = columnCoveragePercentage,
                TablesWithoutDescriptions = tablesWithoutDescriptions,
                ColumnsWithoutDescriptions = columnsWithoutDescriptions
            };
            
            return AnalysisResult<DescriptionGapAnalysis>.CreateSuccess(analysis);
        }
        catch (Exception ex)
        {
            return AnalysisResult<DescriptionGapAnalysis>.CreateFailure($"Analysis failed: {ex.Message}");
        }
    }
    
    /// <summary>
    /// Analyze measure gaps in the model.
    /// Returns fail-visible result (not null on failure).
    /// </summary>
    public AnalysisResult<MeasureGapAnalysis> AnalyzeMeasures(ModelMetadata metadata)
    {
        try
        {
            if (metadata == null)
            {
                return AnalysisResult<MeasureGapAnalysis>.CreateFailure("Model metadata is null");
            }
            
            var businessTables = metadata.Tables
                .Where(t => !IsDateTable(t.Name))
                .ToList();
            
            // Find fact tables (tables with many relationships)
            var factTables = businessTables
                .Where(t => metadata.Relationships.Count(r =>
                    r.FromTable == t.Name || r.ToTable == t.Name) >= 2)
                .ToList();
            
            // Get measures without descriptions
            var measuresWithoutDescriptions = businessTables
                .SelectMany(t => t.Measures
                    .Where(m => string.IsNullOrWhiteSpace(m.Description))
                    .Select(m =>
                    {
                        var context = new MeasureAnalysisContext
                        {
                            MeasureName = m.Name,
                            TableName = t.Name,
                            Expression = m.Expression,
                            DisplayFolder = m.DisplayFolder,
                            ReferencedByMeasureCount = 0, // TODO: Analyze measure dependencies
                            UsedInReportCount = 0 // TODO: Integrate with ABIS if available
                        };
                        
                        var priority = _priorityCalculator.CalculateMeasurePriority(context);
                        
                        return new MeasureGapInfo
                        {
                            TableName = t.Name,
                            MeasureName = m.Name,
                            Expression = m.Expression,
                            Priority = priority.Score,
                            PriorityRationale = priority.Rationale
                        };
                    }))
                .OrderByDescending(m => m.Priority)
                .ToList();
            
            // Generate measure recommendations
            var recommendedMeasures = SuggestMeasures(metadata, factTables);
            
            var analysis = new MeasureGapAnalysis
            {
                MeasuresWithoutDescriptions = measuresWithoutDescriptions,
                RecommendedMeasures = recommendedMeasures
            };
            
            return AnalysisResult<MeasureGapAnalysis>.CreateSuccess(analysis);
        }
        catch (Exception ex)
        {
            return AnalysisResult<MeasureGapAnalysis>.CreateFailure($"Analysis failed: {ex.Message}");
        }
    }
    
    private bool IsDateTable(string tableName)
    {
        return tableName.Contains("Date", StringComparison.OrdinalIgnoreCase) ||
               tableName.Contains("LocalDate", StringComparison.OrdinalIgnoreCase);
    }
    
    private List<string> SuggestMeasures(ModelMetadata metadata, List<TableMetadata> factTables)
    {
        var suggestions = new List<string>();
        
        foreach (var table in factTables)
        {
            var existingMeasureNames = table.Measures
                .Select(m => m.Name.ToLowerInvariant())
                .ToHashSet();
            
            // Suggest COUNTROWS for fact tables (if not exists)
            var countMeasureName = $"Total{table.Name}Records";
            if (!existingMeasureNames.Contains(countMeasureName.ToLowerInvariant()) &&
                !existingMeasureNames.Any(m => m.Contains("count", StringComparison.OrdinalIgnoreCase) && 
                                               m.Contains(table.Name.ToLowerInvariant())))
            {
                suggestions.Add($"COUNTROWS({table.Name}) - Total number of records in {table.Name}");
            }
            
            // Suggest SUM for numeric columns (prioritize key columns)
            var numericColumns = table.Columns
                .Where(c => (c.DataType == "Double" || c.DataType == "Int64") && 
                           !string.IsNullOrWhiteSpace(c.Name))
                .OrderByDescending(c => c.IsKey ? 1 : 0) // Key columns first
                .Take(5) // Limit to top 5 columns per table
                .ToList();
            
            foreach (var column in numericColumns)
            {
                var sumMeasureName = $"Total{table.Name}{column.Name}";
                if (!existingMeasureNames.Contains(sumMeasureName.ToLowerInvariant()) &&
                    !existingMeasureNames.Any(m => m.Contains(column.Name.ToLowerInvariant(), StringComparison.OrdinalIgnoreCase)))
                {
                    suggestions.Add($"SUM({table.Name}[{column.Name}]) - Sum of {column.Name} in {table.Name}");
                }
            }
        }
        
        // Limit to top 10 suggestions (prioritize fact tables)
        return suggestions.Take(10).ToList();
    }
}

/// <summary>
/// Fail-visible result wrapper for analysis operations.
/// </summary>
public class AnalysisResult<T>
{
    public bool Success { get; private set; }
    public T? Value { get; private set; }
    public string? ErrorMessage { get; private set; }
    
    private AnalysisResult(bool success, T? value, string? errorMessage)
    {
        Success = success;
        Value = value;
        ErrorMessage = errorMessage;
    }
    
    public static AnalysisResult<T> CreateSuccess(T value) => new(true, value, null);
    public static AnalysisResult<T> CreateFailure(string errorMessage) => new(false, default, errorMessage);
}

/// <summary>
/// Description gap analysis results.
/// </summary>
public class DescriptionGapAnalysis
{
    public double TableCoveragePercentage { get; init; }
    public double ColumnCoveragePercentage { get; init; }
    public List<TableGapInfo> TablesWithoutDescriptions { get; init; } = new();
    public List<ColumnGapInfo> ColumnsWithoutDescriptions { get; init; } = new();
}

/// <summary>
/// Measure gap analysis results.
/// </summary>
public class MeasureGapAnalysis
{
    public List<MeasureGapInfo> MeasuresWithoutDescriptions { get; init; } = new();
    public List<string> RecommendedMeasures { get; init; } = new();
}

/// <summary>
/// Table gap information with priority.
/// </summary>
public class TableGapInfo
{
    public string TableName { get; init; } = string.Empty;
    public int ColumnCount { get; init; }
    public int MeasureCount { get; init; }
    public int RelationshipCount { get; init; }
    public int Priority { get; init; }
    public string PriorityRationale { get; init; } = string.Empty;
}

/// <summary>
/// Column gap information with priority.
/// </summary>
public class ColumnGapInfo
{
    public string TableName { get; init; } = string.Empty;
    public string ColumnName { get; init; } = string.Empty;
    public string DataType { get; init; } = string.Empty;
    public bool IsKey { get; init; }
    public int Priority { get; init; }
    public string PriorityRationale { get; init; } = string.Empty;
}

/// <summary>
/// Measure gap information with priority.
/// </summary>
public class MeasureGapInfo
{
    public string TableName { get; init; } = string.Empty;
    public string MeasureName { get; init; } = string.Empty;
    public string Expression { get; init; } = string.Empty;
    public int Priority { get; init; }
    public string PriorityRationale { get; init; } = string.Empty;
}

