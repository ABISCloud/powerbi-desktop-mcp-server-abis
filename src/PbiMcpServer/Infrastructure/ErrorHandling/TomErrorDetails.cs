namespace PbiMcpServer.Infrastructure.ErrorHandling;

/// <summary>
/// Comprehensive error details extracted from TOM exceptions
/// </summary>
public class TomErrorDetails
{
    public string PrimaryMessage { get; set; } = string.Empty;
    public string ErrorType { get; set; } = string.Empty;
    
    // Enum-first: structured error code (primary)
    public PbiErrorCode? ErrorCode { get; set; }
    
    // Raw codes: for reference/debugging
    public string? RawXmlaCode { get; set; } // "AMO0021"
    public string? RawAmoCode { get; set; } // "AMO0021"
    
    // Severity for logging and UI
    public PbiErrorSeverity Severity { get; set; } = PbiErrorSeverity.Error;
    
    // Correlation ID for debugging
    public string? CorrelationId { get; set; }
    
    public List<string> InnerMessages { get; set; } = new();
    public List<string> InnerExceptionTypes { get; set; } = new();
    public List<XmlaError> XmlaErrors { get; set; } = new();
    public List<AmoError> AmoErrors { get; set; } = new();
    public Dictionary<string, string> ExceptionData { get; set; } = new();
    public string? FullStackTrace { get; set; }
    public string ComprehensiveMessage { get; set; } = string.Empty;
    
    // Suggestions from validation exceptions (e.g., RelationshipValidationException)
    public List<string> Suggestions { get; set; } = new();
}

/// <summary>
/// XMLA error structure
/// </summary>
public class XmlaError
{
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
}

/// <summary>
/// AMO error structure
/// </summary>
public class AmoError
{
    public string Code { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string Location { get; set; } = string.Empty;
}



























