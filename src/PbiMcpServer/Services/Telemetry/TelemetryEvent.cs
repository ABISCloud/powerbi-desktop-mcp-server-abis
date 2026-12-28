using System.Text.Json.Serialization;

namespace PbiMcpServer.Services.Telemetry;

/// <summary>
/// Base class for all telemetry events.
/// Serialized as JSON Lines format.
/// </summary>
public abstract record TelemetryEvent
{
    /// <summary>
    /// UTC timestamp when event occurred
    /// </summary>
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    
    /// <summary>
    /// Event type identifier (e.g., "gap_analysis_requested")
    /// </summary>
    public abstract string EventType { get; }
    
    /// <summary>
    /// Unique session ID (generated per MCP server instance)
    /// </summary>
    public string SessionId { get; init; } = string.Empty;
    
    /// <summary>
    /// Server version for compatibility tracking
    /// </summary>
    public string ServerVersion { get; init; } = "1.0.0";
}

/// <summary>
/// Logged when gap analysis is requested
/// </summary>
public record GapAnalysisRequestedEvent : TelemetryEvent
{
    public override string EventType => "gap_analysis_requested";
    
    public ModelSizeInfo ModelSize { get; init; } = new();
}

/// <summary>
/// Logged when gap analysis completes successfully
/// </summary>
public record GapAnalysisCompletedEvent : TelemetryEvent
{
    public override string EventType => "gap_analysis_completed";
    
    public bool Success { get; init; }
    public long DurationMs { get; init; }
    public GapAnalysisResults? Results { get; init; }
    public string? ErrorMessage { get; init; }
}

/// <summary>
/// Logged when gap analysis fails
/// </summary>
public record GapAnalysisFailedEvent : TelemetryEvent
{
    public override string EventType => "gap_analysis_failed";
    
    public string ErrorMessage { get; init; } = string.Empty;
    public string? ExceptionType { get; init; }
    public string? StackTrace { get; init; }
    public long DurationMs { get; init; }
}

/// <summary>
/// Logged when user provides feedback (via markdown link callback)
/// </summary>
public record UserFeedbackEvent : TelemetryEvent
{
    public override string EventType => "user_feedback";
    
    public int? NpsScore { get; init; } // 1-10
    public string? AddedDescriptions { get; init; } // "yes", "no", "plan_to"
    public bool? WouldUseAgain { get; init; }
    public string? FreeTextComment { get; init; }
    public string? FeedbackSource { get; init; } // "markdown_link", "api_call"
}

/// <summary>
/// Model size information for context
/// </summary>
public class ModelSizeInfo
{
    public int Tables { get; init; }
    public int Columns { get; init; }
    public int Measures { get; init; }
    public int Relationships { get; init; }
}

/// <summary>
/// Gap analysis results for telemetry
/// </summary>
public class GapAnalysisResults
{
    public double TableCoveragePercent { get; init; }
    public double ColumnCoveragePercent { get; init; }
    public int TablesWithoutDescriptions { get; init; }
    public int ColumnsWithoutDescriptions { get; init; }
    public int MeasuresWithoutDescriptions { get; init; }
    public int RecommendationsGenerated { get; init; }
}

