using System.Text.Json;

namespace PbiMcpServer.Contracts;

/// <summary>
/// The shared context object that flows through the entire Maxim pipeline
/// All services operate on this single DTO
/// </summary>
public record DecisionContext(
    string Operation,                    // Canonical: "model.measureUpdate"
    string ObjectName,                   // e.g., "Sales Amount"
    string ObjectType,                   // e.g., "Measure", "Table", "Column"
    string? Expression,                  // DAX expression (if applicable)
    JsonElement? RequestParameters,      // Original request params (full JSON)
    object? MaximSuggestion,             // Optional Maxim suggestion (future use)
    object? ClientRequest,               // Original client request (for audit)
    string CorrelationId,               // Unique operation ID for tracing
    CallerContext? Caller                // Authorization context (userId, tenantId, roles)
)
{
    /// <summary>
    /// Creates a DecisionContext from MCP tool call parameters
    /// </summary>
    public static DecisionContext FromMcpRequest(
        string operation,
        string correlationId,
        JsonElement? requestParams)
    {
        var objectName = ExtractObjectName(requestParams);
        var objectType = ExtractObjectType(requestParams);
        var expression = ExtractExpression(requestParams);

        return new DecisionContext(
            Operation: operation,
            ObjectName: objectName ?? string.Empty,
            ObjectType: objectType ?? "Unknown",
            Expression: expression,
            RequestParameters: requestParams,
            MaximSuggestion: null,
            ClientRequest: requestParams,
            CorrelationId: correlationId,
            Caller: null // Set by authorization layer
        );
    }

    private static string? ExtractObjectName(JsonElement? requestParams)
    {
        if (!requestParams.HasValue) return null;
        var element = requestParams.Value;

        // Try common property names
        if (element.TryGetProperty("measureName", out var measureName))
            return measureName.GetString();
        if (element.TryGetProperty("tableName", out var tableName))
            return tableName.GetString();
        if (element.TryGetProperty("columnName", out var columnName))
            return columnName.GetString();
        if (element.TryGetProperty("name", out var name))
            return name.GetString();

        return null;
    }

    private static string? ExtractObjectType(JsonElement? requestParams)
    {
        // Infer from operation name or request params
        // This is a simplified version - enhance as needed
        return null;
    }

    private static string? ExtractExpression(JsonElement? requestParams)
    {
        if (!requestParams.HasValue) return null;
        var element = requestParams.Value;

        if (element.TryGetProperty("expression", out var expr))
            return expr.GetString();
        if (element.TryGetProperty("daxExpression", out var daxExpr))
            return daxExpr.GetString();

        return null;
    }

}

/// <summary>
/// Caller context for authorization
/// </summary>
public record CallerContext(
    string? UserId,
    string? TenantId,
    List<string>? Roles,
    List<string>? Scopes
);

