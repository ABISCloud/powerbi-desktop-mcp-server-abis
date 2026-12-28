namespace PbiMcpServer.Infrastructure.Robustness;

/// <summary>
/// Error classification for robustness kernel
/// Classifies errors to determine if they're retryable and how to handle them
/// </summary>
public enum ErrorClassification
{
    /// <summary>
    /// Desktop disconnected - connection lost
    /// </summary>
    DESKTOP_DISCONNECTED,

    /// <summary>
    /// Model was reloaded - session invalidated
    /// </summary>
    MODEL_RELOADED,

    /// <summary>
    /// Engine is busy - transient error, retryable
    /// </summary>
    ENGINE_BUSY,

    /// <summary>
    /// Invalid DAX expression - not retryable
    /// </summary>
    INVALID_DAX,

    /// <summary>
    /// Schema conflict - not retryable
    /// </summary>
    CONFLICT,

    /// <summary>
    /// Operation not supported - not retryable
    /// </summary>
    NOT_SUPPORTED,

    /// <summary>
    /// Unknown error - classify based on exception type
    /// </summary>
    UNKNOWN
}

/// <summary>
/// Error classification result
/// </summary>
public class ClassifiedError
{
    public ErrorClassification Classification { get; set; }
    public bool Retryable { get; set; }
    public string Message { get; set; } = string.Empty;
    public Exception? OriginalException { get; set; }

    public static ClassifiedError Create(ErrorClassification classification, string message, Exception? ex = null)
    {
        var retryable = classification switch
        {
            ErrorClassification.ENGINE_BUSY => true,
            ErrorClassification.DESKTOP_DISCONNECTED => false, // Need to reconnect first
            ErrorClassification.MODEL_RELOADED => false, // Session invalidated
            ErrorClassification.INVALID_DAX => false,
            ErrorClassification.CONFLICT => false,
            ErrorClassification.NOT_SUPPORTED => false,
            _ => false
        };

        return new ClassifiedError
        {
            Classification = classification,
            Retryable = retryable,
            Message = message,
            OriginalException = ex
        };
    }
}

/// <summary>
/// Classifies exceptions into error categories
/// </summary>
public static class ErrorClassifier
{
    /// <summary>
    /// Classifies an exception into an error category
    /// </summary>
    public static ClassifiedError Classify(Exception ex)
    {
        var message = ex.Message.ToLowerInvariant();
        var exceptionType = ex.GetType().Name;

        // Desktop disconnected
        if (message.Contains("not connected") ||
            message.Contains("connection") && message.Contains("lost") ||
            message.Contains("disconnected") ||
            exceptionType.Contains("ConnectionException") ||
            exceptionType.Contains("SocketException"))
        {
            return ClassifiedError.Create(
                ErrorClassification.DESKTOP_DISCONNECTED,
                "Desktop disconnected",
                ex);
        }

        // Model reloaded
        if (message.Contains("model") && (message.Contains("reload") || message.Contains("changed")) ||
            message.Contains("database changed") ||
            message.Contains("session invalidated"))
        {
            return ClassifiedError.Create(
                ErrorClassification.MODEL_RELOADED,
                "Model was reloaded",
                ex);
        }

        // Engine busy
        if (message.Contains("busy") ||
            message.Contains("timeout") ||
            message.Contains("lock") ||
            exceptionType.Contains("TimeoutException"))
        {
            return ClassifiedError.Create(
                ErrorClassification.ENGINE_BUSY,
                "Engine is busy",
                ex);
        }

        // Invalid DAX
        if (message.Contains("dax") ||
            message.Contains("syntax error") ||
            message.Contains("expression") && message.Contains("invalid") ||
            exceptionType.Contains("DaxException"))
        {
            return ClassifiedError.Create(
                ErrorClassification.INVALID_DAX,
                "Invalid DAX expression",
                ex);
        }

        // Conflict
        if (message.Contains("already exists") ||
            message.Contains("duplicate") ||
            message.Contains("conflict") ||
            exceptionType.Contains("InvalidOperationException") && message.Contains("exists"))
        {
            return ClassifiedError.Create(
                ErrorClassification.CONFLICT,
                "Schema conflict",
                ex);
        }

        // Not supported
        if (message.Contains("not supported") ||
            message.Contains("not implemented") ||
            exceptionType.Contains("NotSupportedException"))
        {
            return ClassifiedError.Create(
                ErrorClassification.NOT_SUPPORTED,
                "Operation not supported",
                ex);
        }

        // Unknown
        return ClassifiedError.Create(
            ErrorClassification.UNKNOWN,
            ex.Message,
            ex);
    }
}

