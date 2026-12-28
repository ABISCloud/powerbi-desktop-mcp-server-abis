using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation;

/// <summary>
/// Expression validation context containing expression and metadata
/// </summary>
public class ExpressionContext
{
    /// <summary>
    /// The expression to validate (DAX or M)
    /// </summary>
    public required string Expression { get; init; }

    /// <summary>
    /// Expression language (DAX or M)
    /// </summary>
    public ExpressionLanguage Language { get; init; } = ExpressionLanguage.DAX;

    /// <summary>
    /// Expression type (Measure, CalculatedColumn, TableExpression, etc.)
    /// </summary>
    public ExpressionType Type { get; init; } = ExpressionType.Measure;

    /// <summary>
    /// Optional: TOM Model instance (required for Tier 1 validation)
    /// </summary>
    public Model? Model { get; init; }

    /// <summary>
    /// Optional: Table name (for measure/column validation)
    /// </summary>
    public string? TableName { get; init; }

    /// <summary>
    /// Optional: Additional validation options
    /// </summary>
    public Dictionary<string, object>? Options { get; init; }
}

/// <summary>
/// Expression language type
/// </summary>
public enum ExpressionLanguage
{
    DAX,
    M
}

/// <summary>
/// Expression type for validation context
/// </summary>
public enum ExpressionType
{
    Measure,
    CalculatedColumn,
    TableExpression,
    PowerQueryExpression
}

/// <summary>
/// Unified validation result for all expression types
/// </summary>
public class ExpressionValidationResult
{
    /// <summary>
    /// Whether validation passed
    /// </summary>
    public bool IsValid { get; init; }

    /// <summary>
    /// Validation errors (blocking issues)
    /// </summary>
    public List<string> Errors { get; init; } = new();

    /// <summary>
    /// Validation warnings (non-blocking issues)
    /// </summary>
    public List<string> Warnings { get; init; } = new();

    /// <summary>
    /// Validation tier used
    /// </summary>
    public ValidationTier Tier { get; init; }

    /// <summary>
    /// Validation method used (e.g., "TOM", "Regex", "Structural")
    /// </summary>
    public string ValidationMethod { get; init; } = "Unknown";

    /// <summary>
    /// Error count
    /// </summary>
    public int ErrorCount => Errors.Count;

    /// <summary>
    /// Warning count
    /// </summary>
    public int WarningCount => Warnings.Count;

    /// <summary>
    /// Whether this validation result is authoritative (definitive)
    /// </summary>
    public bool IsAuthoritative => Tier == ValidationTier.Authoritative;
}

/// <summary>
/// Base interface for expression validators implementing tiered validation architecture.
/// 
/// Each validator implements a specific validation tier:
/// - Tier 0 (Structural): Fast, regex-based, zero side effects
/// - Tier 1 (Authoritative): TOM-based, model-bound, creates temporary objects
/// - Tier 2 (OfflineParser): Optional parser libraries (future)
/// 
/// Validators should be composed in a chain, with Tier 0 running first,
/// then Tier 1 if model is available and side effects are acceptable.
/// </summary>
public interface IExpressionValidator
{
    /// <summary>
    /// Validation tier this validator implements
    /// </summary>
    ValidationTier Tier { get; }

    /// <summary>
    /// Expression language this validator supports
    /// </summary>
    ExpressionLanguage SupportedLanguage { get; }

    /// <summary>
    /// Whether this validator is available for the given context
    /// </summary>
    /// <param name="context">Validation context</param>
    /// <returns>True if validator can run, false otherwise</returns>
    bool IsAvailable(ExpressionContext context);

    /// <summary>
    /// Validates an expression using this validator's tier
    /// </summary>
    /// <param name="context">Validation context</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Validation result</returns>
    Task<ExpressionValidationResult> ValidateAsync(ExpressionContext context, CancellationToken cancellationToken = default);
}

