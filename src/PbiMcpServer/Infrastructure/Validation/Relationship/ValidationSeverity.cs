namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Severity levels for relationship validation issues
/// </summary>
public enum ValidationSeverity
{
    /// <summary>
    /// Critical error - relationship creation must be blocked
    /// </summary>
    Error = 0,

    /// <summary>
    /// Warning - relationship may work but has risks or modeling issues
    /// </summary>
    Warning = 1,

    /// <summary>
    /// Informational - best practice recommendation
    /// </summary>
    Info = 2
}

