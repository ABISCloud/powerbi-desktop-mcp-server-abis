namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Constants for autodoc functionality
/// Extracted from AutodocWorkflowDefinition.cs
/// </summary>
public static class AutodocConstants
{
    /// <summary>
    /// Bridge URL for ABIS Desktop MCP communication
    /// </summary>
    public const string AbisBridgeUrl = "http://127.0.0.1:8765";
    
    /// <summary>
    /// Bridge endpoint for health check (GET request)
    /// </summary>
    public const string BridgeHealthEndpoint = "/mcp/health";
    
    /// <summary>
    /// Bridge endpoint for slice operations (POST request)
    /// </summary>
    public const string BridgeSliceGetEndpoint = "/mcp/slice/get";

    /// <summary>
    /// Bridge endpoint for graph query operations (POST request)
    /// </summary>
    public const string BridgeGraphQueryEndpoint = "/mcp/graph/query";

    /// <summary>
    /// Bridge endpoint for graph lineage operations (POST request)
    /// </summary>
    public const string BridgeGraphLineageEndpoint = "/mcp/graph/lineage";

    /// <summary>
    /// Bridge endpoint for graph enrichment operations (POST request)
    /// </summary>
    public const string BridgeGraphEnrichNodesEndpoint = "/mcp/graph/enrich-nodes";

    /// <summary>
    /// Bridge endpoint for bulk node-ID resolution (POST request).
    /// Resolves N (nodeType, name[, tableName]) specs to node IDs in one HTTP call,
    /// replacing N serial /graph/query calls that caused 30s queue-depth timeouts.
    /// </summary>
    public const string BridgeGraphResolveNodesBulkEndpoint = "/mcp/graph/resolve-nodes-bulk";
    
    /// <summary>
    /// HTTP timeout for bridge health checks and slice retrieval
    /// </summary>
    public static readonly TimeSpan BridgeHttpTimeout = TimeSpan.FromSeconds(30);
    
    /// <summary>
    /// Maximum number of retry attempts for ABIS bridge operations
    /// </summary>
    public const int MaxRetryAttempts = 3;
    
    /// <summary>
    /// Initial delay between retry attempts (exponential backoff starts here)
    /// </summary>
    public static readonly TimeSpan InitialRetryDelay = TimeSpan.FromSeconds(2);
    
    /// <summary>
    /// Validation constants
    /// </summary>
    public static class ValidationConstants
    {
        /// <summary>
        /// Table name patterns to exclude from business table validation (date tables)
        /// </summary>
        public static readonly string[] DateTableNamePatterns = new[]
        {
            "Date",
            "LocalDate"
        };
    }
}
