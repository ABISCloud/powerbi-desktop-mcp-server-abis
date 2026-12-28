using PbiMcpServer.Contracts;

namespace PbiMcpServer.Mcp;

/// <summary>
/// Maps MCP tool names to operation descriptors with routing decisions
/// </summary>
public class McpToolRouter
{
    private readonly ToolNameNormalizer _normalizer;
    // Map uses ONLY canonical names: "model.measureUpdate"
    private static readonly Dictionary<string, OperationDescriptor> _toolMap = new()
    {
        // Measure operations - canonical format: "model.measureCreate"
        { "model.measureCreate", new OperationDescriptor("model.measureCreate", "Measure", null, RequiresExpression: true, RequiresAbisRules: true, RequiresAuthorization: false) },
        { "model.measureUpdate", new OperationDescriptor("model.measureUpdate", "Measure", null, RequiresExpression: true, RequiresAbisRules: true, RequiresAuthorization: false) },
        { "model.measureDelete", new OperationDescriptor("model.measureDelete", "Measure", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        
        // Table operations
        { "model.tableCreate", new OperationDescriptor("model.tableCreate", "Table", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        { "model.tableUpdate", new OperationDescriptor("model.tableUpdate", "Table", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        { "model.tableDelete", new OperationDescriptor("model.tableDelete", "Table", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        
        // Column operations
        { "model.columnCreate", new OperationDescriptor("model.columnCreate", "Column", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        { "model.columnUpdate", new OperationDescriptor("model.columnUpdate", "Column", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        { "model.columnDelete", new OperationDescriptor("model.columnDelete", "Column", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        
        // Relationship operations
        { "model.relationshipCreate", new OperationDescriptor("model.relationshipCreate", "Relationship", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        { "model.relationshipUpdate", new OperationDescriptor("model.relationshipUpdate", "Relationship", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        { "model.relationshipDelete", new OperationDescriptor("model.relationshipDelete", "Relationship", null, RequiresExpression: false, RequiresAbisRules: true, RequiresAuthorization: false) },
        
        // Read operations (may require authorization)
        { "listTables", new OperationDescriptor("listTables", "Table", null, RequiresExpression: false, RequiresAbisRules: false, RequiresAuthorization: false) },
        { "listMeasures", new OperationDescriptor("listMeasures", "Measure", null, RequiresExpression: false, RequiresAbisRules: false, RequiresAuthorization: false) },
        // ... etc - add more as needed
    };

    public McpToolRouter(ToolNameNormalizer normalizer)
    {
        _normalizer = normalizer;
    }

    /// <summary>
    /// Routes MCP tool name to operation descriptor
    /// </summary>
    public OperationDescriptor? RouteTool(string toolName)
    {
        // Normalize to canonical format first
        var canonical = _normalizer.NormalizeToCanonical(toolName);
        
        if (_toolMap.TryGetValue(canonical, out var descriptor))
            return descriptor;

        return null;
    }

    /// <summary>
    /// Checks if tool requires Maxim orchestration (governance pipeline)
    /// </summary>
    public bool RequiresOrchestration(string toolName)
    {
        var descriptor = RouteTool(toolName);
        return descriptor != null && descriptor.RequiresAbisRules;
    }

    /// <summary>
    /// Checks if tool requires authorization check (security)
    /// </summary>
    public bool RequiresAuthorization(string toolName)
    {
        var descriptor = RouteTool(toolName);
        return descriptor != null && descriptor.RequiresAuthorization;
    }

    /// <summary>
    /// Checks if tool can execute directly without orchestration
    /// </summary>
    public bool DirectExecutionAllowed(string toolName)
    {
        var descriptor = RouteTool(toolName);
        return descriptor != null && !descriptor.RequiresAbisRules;
    }
}

/// <summary>
/// Operation descriptor for routing decisions
/// </summary>
public record OperationDescriptor(
    string Operation,           // Canonical: "model.measureUpdate"
    string ObjectType,
    string? ObjectName,
    bool RequiresExpression,
    bool RequiresAbisRules,
    bool RequiresAuthorization
);

