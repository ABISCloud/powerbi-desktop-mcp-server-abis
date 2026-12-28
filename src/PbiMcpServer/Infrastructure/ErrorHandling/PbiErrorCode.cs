namespace PbiMcpServer.Infrastructure.ErrorHandling;

/// <summary>
/// Simplified error codes for Power BI operations
/// Note: Simplified in Phase 4 - kept only what's needed for basic error classification
/// </summary>
public enum PbiErrorCode
{
    Unknown,
    InvalidExpression  // Used by DaxExpressionValidator
}

/// <summary>
/// Error severity levels
/// </summary>
public enum PbiErrorSeverity
{
    Info,
    Warning,
    Error,
    Critical
}


























