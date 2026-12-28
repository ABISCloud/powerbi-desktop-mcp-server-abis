namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Exception thrown when relationship validation fails
/// Includes suggestions for how to fix the issue
/// </summary>
public class RelationshipValidationException : InvalidOperationException
{
    public List<string> Suggestions { get; }
    public string? ErrorCode { get; }

    public RelationshipValidationException(string message, List<string>? suggestions = null, string? errorCode = null)
        : base(message)
    {
        Suggestions = suggestions ?? new List<string>();
        ErrorCode = errorCode;
    }

    public RelationshipValidationException(string message, Exception innerException, List<string>? suggestions = null, string? errorCode = null)
        : base(message, innerException)
    {
        Suggestions = suggestions ?? new List<string>();
        ErrorCode = errorCode;
    }
}





















































































