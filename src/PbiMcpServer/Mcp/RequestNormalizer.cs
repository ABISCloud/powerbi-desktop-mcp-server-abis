using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Telemetry;

namespace PbiMcpServer.Mcp;

/// <summary>
/// Normalizes MCP request parameters into DecisionContext
/// </summary>
public class RequestNormalizer
{
    private readonly OperationTelemetry _telemetry;
    private readonly ToolNameNormalizer _normalizer;

    public RequestNormalizer(OperationTelemetry telemetry, ToolNameNormalizer normalizer)
    {
        _telemetry = telemetry;
        _normalizer = normalizer;
    }

    /// <summary>
    /// Normalizes request into DecisionContext
    /// CRITICAL: Enforces canonical operation naming at boundary
    /// </summary>
    public DecisionContext NormalizeRequest(
        string operation,
        JsonElement? requestParams,
        string correlationId)
    {
        // CRITICAL: Normalize operation to canonical format and validate
        // This ensures all operations use consistent naming (model.measureUpdate, not measureUpdate)
        var canonicalOperation = _normalizer.NormalizeToCanonical(operation);
        
        // Validate canonical format for model operations
        if (canonicalOperation.StartsWith("model.", StringComparison.OrdinalIgnoreCase))
        {
            // Model operations must be in canonical format: model.{objectType}{action}
            if (!IsCanonicalModelOperation(canonicalOperation))
            {
                throw new ArgumentException(
                    $"Operation '{operation}' normalized to '{canonicalOperation}' is not in canonical format. " +
                    "Expected: model.{objectType}{action} (e.g., model.measureUpdate)",
                    nameof(operation));
            }
        }

        // Create DecisionContext using canonical operation name
        var context = DecisionContext.FromMcpRequest(canonicalOperation, correlationId, requestParams);

        // Log normalization
        _telemetry.LogEvent(
            correlationId,
            TelemetryEventType.OperationStart,
            new Dictionary<string, object>
            {
                { "operation", operation },
                { "canonicalOperation", canonicalOperation },
                { "objectName", context.ObjectName },
                { "objectType", context.ObjectType },
                { "hasExpression", context.Expression != null }
            }
        );

        return context;
    }

    private static bool IsCanonicalModelOperation(string operation)
    {
        // Canonical format: model.{objectType}{action}
        // Examples: model.measureUpdate, model.tableCreate, model.relationshipDelete
        if (!operation.StartsWith("model.", StringComparison.OrdinalIgnoreCase))
            return false;

        var afterModel = operation.Substring(6); // After "model."
        if (string.IsNullOrEmpty(afterModel))
            return false;

        // Must have objectType and action (camelCase action starts with capital)
        // Simple validation: check for camelCase pattern
        return afterModel.Length > 0 && char.IsLower(afterModel[0]);
    }
}

