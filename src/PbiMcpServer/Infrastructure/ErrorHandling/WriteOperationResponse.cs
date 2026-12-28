namespace PbiMcpServer.Infrastructure.ErrorHandling;

/// <summary>
/// Common interface for all write operation responses
/// Ensures predictable structure for MCP clients
/// </summary>
public interface IWriteOperationResponse
{
    bool Success { get; }
    List<string> Warnings { get; }
    string? CorrelationId { get; }
}

/// <summary>
/// MCP-compliant error response structure
/// Typed contract for reliable client parsing
/// </summary>
public class WriteOperationErrorResponse : IWriteOperationResponse
{
    public bool Success { get; set; } = false;
    public PbiErrorCode? ErrorCode { get; set; }
    public PbiErrorSeverity Severity { get; set; } = PbiErrorSeverity.Error;
    public string Message { get; set; } = string.Empty;
    public List<string> Suggestions { get; set; } = new();
    public List<string> Warnings { get; set; } = new();
    public string? CorrelationId { get; set; }
    public Dictionary<string, object>? Context { get; set; }
    
    // Only include in debug mode (driven by configuration)
    public string? StackTrace { get; set; }
    public string? ErrorType { get; set; }
}

/// <summary>
/// Success response structure
/// </summary>
public class WriteOperationSuccessResponse : IWriteOperationResponse
{
    public bool Success { get; set; } = true;
    public string Message { get; set; } = string.Empty;
    public object? Result { get; set; }
    public List<string> Warnings { get; set; } = new();
    public string? CorrelationId { get; set; }
}
























































































