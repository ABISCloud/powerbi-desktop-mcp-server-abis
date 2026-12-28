using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Services.Documentation;

namespace PbiMcpServer.Services.Context;

public interface IWorkspaceContextResolver
{
    Task<WorkspaceContext> GetFullContextAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Shared service that manages current workspace context from ABIS workspace slice.
/// 
/// PATTERN: "Refresh on Demand"
/// - Call RefreshContextAsync() (via abis_get_current_workspace) to update the cached context
/// - Other tools read from the cached context via GetCachedContext()
/// - This ensures all tools operate on the SAME workspace that was explicitly set
/// 
/// This prevents the "stale data" bug where:
/// - User switches workspace in ABIS Desktop
/// - Some tools fetch fresh data, others use cached/stale data
/// - Result: mixed data from different workspaces
/// </summary>
public class CurrentWorkspaceService : IWorkspaceContextResolver
{
    private readonly AbisBridgeClient _abisBridgeClient;
    private readonly ILogger<CurrentWorkspaceService>? _logger;
    
    // Cached context - updated by RefreshContextAsync(), read by other tools
    private WorkspaceContext? _cachedContext;
    private DateTime? _cachedAt;
    private readonly object _cacheLock = new();

    public CurrentWorkspaceService(AbisBridgeClient abisBridgeClient, ILogger<CurrentWorkspaceService>? logger = null)
    {
        _abisBridgeClient = abisBridgeClient ?? throw new ArgumentNullException(nameof(abisBridgeClient), 
            "AbisBridgeClient is required. Cannot fetch workspace context without ABIS connection.");
        _logger = logger;
    }
    
    /// <summary>
    /// Gets the cached workspace context. Returns null if not yet refreshed.
    /// Call RefreshContextAsync() first to populate the cache.
    /// </summary>
    public WorkspaceContext? GetCachedContext()
    {
        lock (_cacheLock)
        {
            return _cachedContext;
        }
    }

    public string? TryGetCachedWorkspaceId()
    {
        lock (_cacheLock)
        {
            return _cachedContext?.WorkspaceId;
        }
    }
    
    /// <summary>
    /// Gets the cached context or throws if not available.
    /// Use this when you REQUIRE the context to be set (via abis_get_current_workspace).
    /// </summary>
    public virtual WorkspaceContext GetRequiredCachedContext()
    {
        lock (_cacheLock)
        {
            if (_cachedContext == null)
            {
                throw new InvalidOperationException(
                    "Workspace context not initialized. Call 'abis_get_current_workspace' first to establish the active workspace context. " +
                    "This ensures all operations use the same workspace.");
            }
            return _cachedContext;
        }
    }
    
    /// <summary>
    /// Checks if the cached context matches the given workspace/graph IDs.
    /// Returns false if no cached context or IDs don't match.
    /// </summary>
    public bool IsCachedContextValid(string expectedWorkspaceId, string? expectedGraphId = null)
    {
        lock (_cacheLock)
        {
            if (_cachedContext == null)
                return false;
                
            if (!_cachedContext.WorkspaceId.Equals(expectedWorkspaceId, StringComparison.OrdinalIgnoreCase))
                return false;
                
            if (!string.IsNullOrWhiteSpace(expectedGraphId) && 
                !string.Equals(_cachedContext.GraphId, expectedGraphId, StringComparison.OrdinalIgnoreCase))
                return false;
                
            return true;
        }
    }
    
    /// <summary>
    /// Gets when the context was last refreshed.
    /// </summary>
    public DateTime? GetCachedAt()
    {
        lock (_cacheLock)
        {
            return _cachedAt;
        }
    }
    
    /// <summary>
    /// Refreshes the cached context from ABIS workspace slice.
    /// This is the PRIMARY method to update the shared workspace state.
    /// Called by abis_get_current_workspace to establish the "source of truth".
    /// </summary>
    public virtual async Task<WorkspaceContext> RefreshContextAsync(CancellationToken cancellationToken = default)
    {
        _logger?.LogInformation("Refreshing workspace context from ABIS workspace slice...");
        
        var context = await FetchFullContextFromAbisAsync(cancellationToken);
        
        lock (_cacheLock)
        {
            _cachedContext = context;
            _cachedAt = DateTime.UtcNow;
        }
        
        _logger?.LogInformation(
            "Workspace context cached: workspaceId={WorkspaceId}, graphId={GraphId}, modelPath={ModelPath}, cachedAt={CachedAt}",
            context.WorkspaceId, context.GraphId, context.ModelPath ?? "(none)", _cachedAt);
        
        return context;
    }
    
    /// <summary>
    /// Clears the cached context. Call when you need to force a refresh.
    /// </summary>
    public void ClearCache()
    {
        lock (_cacheLock)
        {
            _cachedContext = null;
            _cachedAt = null;
        }
        _logger?.LogInformation("Workspace context cache cleared");
    }

    /// <summary>
    /// Gets the current workspace and graph IDs from ABIS workspace slice.
    /// PREFER using GetCachedContext() or RefreshContextAsync() instead.
    /// </summary>
    public async Task<(string WorkspaceId, string GraphId)> GetWorkspaceContextAsync(CancellationToken cancellationToken = default)
    {
        var context = await FetchFullContextFromAbisAsync(cancellationToken);
        return (context.WorkspaceId, context.GraphId);
    }

    /// <summary>
    /// Gets the full workspace context. Returns the cached context when available — this avoids
    /// a repeated 30-second workspace-slice HTTP fetch on every enrich_abis_graph call for large
    /// graphs (P0-2 known issue: workspace slice timeout).
    /// Cache is populated by abis_get_current_workspace (via RefreshContextAsync).
    /// Call RefreshContextAsync() explicitly when a forced refresh is required.
    /// </summary>
    public virtual async Task<WorkspaceContext> GetFullContextAsync(CancellationToken cancellationToken = default)
    {
        lock (_cacheLock)
        {
            if (_cachedContext != null)
                return _cachedContext;
        }

        return await RefreshContextAsync(cancellationToken).ConfigureAwait(false);
    }
    
    /// <summary>
    /// Internal method to fetch full context from ABIS workspace slice.
    /// Extracts workspaceId, graphId, workspaceName, AND modelPath.
    /// </summary>
    private async Task<WorkspaceContext> FetchFullContextFromAbisAsync(CancellationToken cancellationToken)
    {
        _logger?.LogDebug("Fetching full workspace context from ABIS workspace slice...");
        
        var sliceResult = await _abisBridgeClient.GetSliceAsync("workspace", cancellationToken: cancellationToken);
        
        if (!sliceResult.Success || sliceResult.Data == null)
        {
            var errorMessage = $"Failed to fetch ABIS workspace slice: {sliceResult.Error ?? sliceResult.Warning ?? "Unknown error"}";
            _logger?.LogError(errorMessage);
            throw new InvalidOperationException(errorMessage);
        }

        JsonNode node = sliceResult.Data;
        
        // Handle nested data structure
        if (node["data"] is JsonNode innerData)
        {
            node = innerData;
        }

        var workspaceId = node["currentWorkspaceId"]?.GetValue<string>();
        var graphId = node["currentGraphId"]?.GetValue<string>();

        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            throw new InvalidOperationException(
                "ABIS workspace slice does not contain currentWorkspaceId. " +
                "Ensure ABIS Desktop MCP is connected with an active workspace.");
        }

        if (string.IsNullOrWhiteSpace(graphId))
        {
            throw new InvalidOperationException(
                "ABIS workspace slice does not contain currentGraphId. " +
                "Ensure ABIS Desktop MCP has an active graph selected.");
        }

        // Extract workspace name and modelPath from repositories array
        string? workspaceName = null;
        string? modelPath = null;
        string? reportPath = null;
        
        if (node["repositories"] is JsonArray repos)
        {
            foreach (var repo in repos)
            {
                var repoId = repo?["id"]?.GetValue<string>();
                if (repoId == workspaceId)
                {
                    workspaceName = repo?["name"]?.GetValue<string>();
                    modelPath = repo?["modelPath"]?.GetValue<string>();
                    reportPath = repo?["reportPath"]?.GetValue<string>();
                    break;
                }
            }
        }
        
        // Fallback: try to get workspace name from availableGraphs if not in repositories
        if (string.IsNullOrWhiteSpace(workspaceName) && 
            node["availableGraphs"] is JsonObject availableGraphs && 
            availableGraphs[workspaceId] is JsonArray graphs && 
            graphs.Count > 0)
        {
            foreach (var graph in graphs)
            {
                var id = graph?["id"]?.GetValue<string>();
                if (id == graphId)
                {
                    workspaceName = graph?["name"]?.GetValue<string>();
                    break;
                }
            }
        }

        _logger?.LogInformation(
            "Full workspace context from ABIS: workspaceId={WorkspaceId}, graphId={GraphId}, name={Name}, modelPath={ModelPath}", 
            workspaceId, graphId, workspaceName ?? "(not found)", modelPath ?? "(not found)");

        return new WorkspaceContext
        {
            WorkspaceId = workspaceId,
            GraphId = graphId,
            WorkspaceName = workspaceName,
            ModelPath = modelPath,
            ReportPath = reportPath
        };
    }
}

/// <summary>
/// Represents the workspace context from ABIS workspace slice.
/// This is the "source of truth" for the current active workspace.
/// </summary>
public class WorkspaceContext
{
    /// <summary>
    /// The current workspace ID (GUID) from ABIS currentWorkspaceId.
    /// </summary>
    public required string WorkspaceId { get; set; }
    
    /// <summary>
    /// The current graph ID (GUID) from ABIS currentGraphId.
    /// </summary>
    public required string GraphId { get; set; }
    
    /// <summary>
    /// The human-readable workspace/repository name.
    /// </summary>
    public string? WorkspaceName { get; set; }
    
    /// <summary>
    /// The full path to the model.bim file for the active workspace.
    /// This is used to validate that TOM connection matches the ABIS workspace.
    /// </summary>
    public string? ModelPath { get; set; }
    
    /// <summary>
    /// The full path to the report.json file for the active workspace.
    /// </summary>
    public string? ReportPath { get; set; }
}
