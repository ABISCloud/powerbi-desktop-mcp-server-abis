namespace PbiMcpServer.Services.Rules;

/// <summary>
/// Classifies table expressions by risk level for TOM API safety
/// </summary>
public interface ITableRiskClassifier
{
    /// <summary>
    /// Classifies expression risk level
    /// </summary>
    TableExpressionRisk ClassifyExpression(string expression, ModelMetadata? modelMetadata = null);
}

/// <summary>
/// Risk levels for table expressions
/// </summary>
public enum TableExpressionRisk
{
    /// <summary>
    /// Low risk: Contract-based functions with no model dependencies
    /// Examples: CALENDAR, GENERATESERIES
    /// Always allowed when CLEAN
    /// </summary>
    Low,
    
    /// <summary>
    /// Medium risk: Evaluation-triggering or model-dependent expressions
    /// Examples: SELECTCOLUMNS, SUMMARIZECOLUMNS, FILTER (unless inputs proven typed)
    /// Allowed when CLEAN + user opt-in
    /// </summary>
    Medium,
    
    /// <summary>
    /// High risk: Type inference triggers
    /// Examples: DATATABLE, constant rows with explicit types
    /// Always blocked
    /// </summary>
    High
}

/// <summary>
/// Model metadata for risk classification context
/// </summary>
public class ModelMetadata
{
    public bool HasExistingTables { get; set; }
    public bool HasExistingColumns { get; set; }
    
    /// <summary>
    /// Indicates if a specific table is a calculated table (has CalculatedPartitionSource)
    /// Key: Table name, Value: true if calculated table
    /// </summary>
    public Dictionary<string, bool>? TableIsCalculated { get; set; }
    
    /// <summary>
    /// List of existing column names in a specific table (for uniqueness checking)
    /// Key: Table name, Value: List of column names
    /// </summary>
    public Dictionary<string, List<string>>? TableColumns { get; set; }
    
    // Add more metadata as needed for classification
}

