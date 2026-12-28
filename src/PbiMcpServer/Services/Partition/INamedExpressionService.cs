namespace PbiMcpServer.Services.Partition;

/// <summary>
/// Service for Shared M (NamedExpression) CRUD operations
/// </summary>
public interface INamedExpressionService
{
    /// <summary>
    /// Lists all Shared M expressions (NamedExpressions) in the model
    /// </summary>
    Task<List<NamedExpressionInfo>> ListNamedExpressionsAsync(CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Gets the full M expression for a NamedExpression
    /// </summary>
    Task<NamedExpressionInfo> GetNamedExpressionAsync(string name, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Creates a new Shared M expression (NamedExpression)
    /// </summary>
    Task CreateNamedExpressionAsync(string name, string expression, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Updates an existing Shared M expression
    /// </summary>
    Task UpdateNamedExpressionAsync(string name, string expression, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Deletes a Shared M expression
    /// </summary>
    Task DeleteNamedExpressionAsync(string name, bool confirm, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Gets list of partitions that reference this NamedExpression (best-effort, heuristic)
    /// </summary>
    Task<List<string>> GetDependentPartitionsAsync(string expressionName, CancellationToken cancellationToken = default);
}

/// <summary>
/// NamedExpression metadata information
/// </summary>
public class NamedExpressionInfo
{
    public string Name { get; set; } = string.Empty;
    public string Kind { get; set; } = string.Empty; // "M"
    public string Expression { get; set; } = string.Empty;
    public int ExpressionLength => Expression.Length;
    public string? ExpressionPreview => Expression.Length > 200 ? Expression.Substring(0, 200) : Expression;
}

/// <summary>
/// Centralized dependency detection warning text
/// </summary>
public static class DependencyDetectionWarnings
{
    public const string StandardWarning = 
        "Dependency detection is best-effort, heuristic, and not exhaustive. " +
        "TOM does not provide a dependency graph. " +
        "References may be missed or falsely detected.";
}

