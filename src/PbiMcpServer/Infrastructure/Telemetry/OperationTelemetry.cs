namespace PbiMcpServer.Infrastructure.Telemetry;

/// <summary>
/// Tracks operation lifecycle with correlation IDs and structured events
/// </summary>
public class OperationTelemetry
{
    private readonly Dictionary<string, List<TelemetryEvent>> _operationHistory = new();
    private readonly object _lock = new();

    /// <summary>
    /// Generates a unique correlation ID for an operation
    /// </summary>
    public string GenerateCorrelationId()
    {
        return $"op-{DateTime.UtcNow:yyyy-MM-dd-HHmmss}-{Guid.NewGuid():N}";
    }
    
    /// <summary>
    /// Logs a structured telemetry event
    /// </summary>
    public void LogEvent(
        string correlationId,
        TelemetryEventType eventType,
        Dictionary<string, object>? properties = null)
    {
        if (string.IsNullOrWhiteSpace(correlationId))
            return;

        var evt = new TelemetryEvent
        {
            CorrelationId = correlationId,
            EventType = eventType,
            Timestamp = DateTime.UtcNow,
            Properties = properties ?? new Dictionary<string, object>()
        };

        lock (_lock)
        {
            if (!_operationHistory.ContainsKey(correlationId))
            {
                _operationHistory[correlationId] = new List<TelemetryEvent>();
            }
            _operationHistory[correlationId].Add(evt);
        }
    }

    /// <summary>
    /// Gets all events for a correlation ID
    /// </summary>
    public List<TelemetryEvent> GetEvents(string correlationId)
    {
        lock (_lock)
        {
            return _operationHistory.TryGetValue(correlationId, out var events)
                ? new List<TelemetryEvent>(events)
                : new List<TelemetryEvent>();
        }
    }

    /// <summary>
    /// Cleans up old events (older than retention period)
    /// </summary>
    public void CleanupOldEvents(TimeSpan retentionPeriod)
    {
        var cutoff = DateTime.UtcNow - retentionPeriod;
        lock (_lock)
        {
            var keysToRemove = new List<string>();
            foreach (var kvp in _operationHistory)
            {
                var recentEvents = kvp.Value.Where(e => e.Timestamp >= cutoff).ToList();
                if (recentEvents.Count == 0)
                {
                    keysToRemove.Add(kvp.Key);
                }
                else
                {
                    _operationHistory[kvp.Key] = recentEvents;
                }
            }
            foreach (var key in keysToRemove)
            {
                _operationHistory.Remove(key);
            }
        }
    }
}

public enum TelemetryEventType
{
    OperationStart,
    GuidanceCalculated,
    EnforcementCompleted,
    ExecutionCompleted,
    AutoFixApplied,
    OperationCompleted,
    OperationFailed
}

public class TelemetryEvent
{
    public string CorrelationId { get; set; } = string.Empty;
    public TelemetryEventType EventType { get; set; }
    public DateTime Timestamp { get; set; }
    public Dictionary<string, object> Properties { get; set; } = new();
}

