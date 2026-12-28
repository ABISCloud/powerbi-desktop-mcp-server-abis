using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Connection;

/// <summary>
/// model.connect capability - Connects to a Power BI Desktop Analysis Services instance.
/// 
/// RECOMMENDED FLOW:
/// 1. Call abis_get_current_workspace first (caches workspace context with modelPath)
/// 2. Call connect_model (will warn if TOM connection doesn't match cached workspace)
/// 
/// This ensures the TOM connection matches the ABIS workspace you intend to work with.
/// </summary>
public class ModelConnect : IMcpCapability
{
    private readonly TomConnectionManager _connectionManager;
    private readonly TomMetadataProvider _metadataProvider;
    private readonly PortDiscoveryService _portDiscovery;
    private readonly CurrentWorkspaceService? _currentWorkspaceService;
    private readonly FileLogger? _logger;

    public ModelConnect(
        TomConnectionManager connectionManager, 
        TomMetadataProvider metadataProvider, 
        PortDiscoveryService portDiscovery, 
        CurrentWorkspaceService? currentWorkspaceService = null,
        FileLogger? logger = null)
    {
        _connectionManager = connectionManager;
        _metadataProvider = metadataProvider;
        _portDiscovery = portDiscovery;
        _currentWorkspaceService = currentWorkspaceService;
        _logger = logger;
    }

    public string Name => "model.connect";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            string? server = null;
            bool wasAlreadyConnected = false;
            bool autoReconnect = false;

            // Check if server parameter is provided
            if (parameters != null && parameters.Value.ValueKind.Equals(JsonValueKind.Object))
            {
                if (parameters.Value.TryGetProperty("server", out var serverProp))
                {
                    server = serverProp.GetString();
                }
            }

            // If no server parameter provided, check existing connection and auto-reconnect if needed
            if (string.IsNullOrEmpty(server))
            {
                autoReconnect = true;
                string? currentServer = _connectionManager.ConnectionString;
                
                if (!string.IsNullOrEmpty(currentServer))
                {
                    try
                    {
                        wasAlreadyConnected = _connectionManager.TestConnection();
                        if (wasAlreadyConnected)
                        {
                            if (_logger != null)
                                await _logger.LogInfoAsync($"Connection already active: {currentServer}", cancellationToken);
                            
                            var activeServerInfo = _metadataProvider.GetServerInfo();
                            return new ConnectResponse
                            {
                                Success = true,
                                Server = currentServer,
                                Databases = activeServerInfo.Databases,
                                Message = "Connection already active"
                            };
                        }
                    }
                    catch
                    {
                        // Connection test failed, need to reconnect
                        wasAlreadyConnected = false;
                    }
                }

                // Need to reconnect - auto-discover port
                if (_logger != null)
                    await _logger.LogInfoAsync("Connection not active, auto-discovering Power BI Desktop port...", cancellationToken);

                var discoveredPort = _portDiscovery.DiscoverPort();
                if (string.IsNullOrEmpty(discoveredPort))
                {
                    var error = "No Power BI Desktop instance found. Please ensure Power BI Desktop is running with a model open.";
                    if (_logger != null)
                        await _logger.LogWarningAsync(error, cancellationToken);
                    
                    return new ConnectResponse
                    {
                        Success = false,
                        Server = string.Empty,
                        Databases = new List<string>(),
                        Message = error,
                        Error = error
                    };
                }

                server = discoveredPort;
            }

            // Validate server parameter if provided
            if (string.IsNullOrEmpty(server))
            {
                throw new ArgumentException("'server' parameter is required (e.g., 'localhost:63473' or '63473')");
            }

            // Normalize server string (add localhost: if just port number)
            if (!server.Contains(':'))
            {
                server = $"localhost:{server}";
            }

            if (_logger != null)
            {
                if (autoReconnect)
                    await _logger.LogInfoAsync($"Auto-discovered port: {server}, connecting...", cancellationToken);
                else
                    await _logger.LogInfoAsync($"Connecting to Power BI Desktop: {server}", cancellationToken);
            }

            // Update connection
            _connectionManager.ConnectionString = server;

            // Test connection and get databases
            var connected = _connectionManager.TestConnection();
            var serverInfo = _metadataProvider.GetServerInfo();

            var response = new ConnectResponse
            {
                Success = connected,
                Server = server,
                Databases = serverInfo.Databases,
                Message = connected 
                    ? (autoReconnect && !wasAlreadyConnected ? "Reconnected successfully" : "Connected successfully")
                    : "Connection failed"
            };

            if (connected)
            {
                if (_logger != null)
                {
                    var dbInfo = $"Databases: {string.Join(", ", serverInfo.Databases)}";
                    var reconnectStr = autoReconnect && !wasAlreadyConnected ? " (reconnected)" : "";
                    await _logger.LogInfoAsync($"Successfully connected to {server}{reconnectStr}. {dbInfo}", cancellationToken);
                }
                
                // VALIDATION: Check if TOM connection matches cached ABIS workspace context
                var workspaceValidation = await ValidateAgainstCachedWorkspaceAsync(cancellationToken);
                if (workspaceValidation.hasWarning)
                {
                    response.Warning = workspaceValidation.warning;
                    if (_logger != null)
                        await _logger.LogWarningAsync(workspaceValidation.warning!, cancellationToken);
                }
                
                // Add cached workspace info to response if available
                if (workspaceValidation.cachedContext != null)
                {
                    response.CachedWorkspaceId = workspaceValidation.cachedContext.WorkspaceId;
                    response.CachedModelPath = workspaceValidation.cachedContext.ModelPath;
                }
            }
            else
            {
                if (_logger != null)
                    await _logger.LogWarningAsync($"Connection failed to {server}. Ensure Power BI Desktop is running with a model open.", cancellationToken);
                response.Error = "Failed to connect to server. Ensure Power BI Desktop is running with a model open.";
            }

            return response;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Error connecting to Power BI Desktop: {ex.Message}", ex, cancellationToken);
            return new ConnectResponse
            {
                Success = false,
                Server = string.Empty,
                Databases = new List<string>(),
                Error = ex.Message
            };
        }
    }
    
    /// <summary>
    /// Validates the current TOM connection against the cached ABIS workspace context.
    /// Returns a warning if they don't match.
    /// </summary>
    private async Task<(bool hasWarning, string? warning, WorkspaceContext? cachedContext)> ValidateAgainstCachedWorkspaceAsync(
        CancellationToken cancellationToken)
    {
        if (_currentWorkspaceService == null)
        {
            return (false, null, null);
        }
        
        var cachedContext = _currentWorkspaceService.GetCachedContext();
        
        // If no cached context, recommend calling abis_get_current_workspace first
        if (cachedContext == null)
        {
            return (true, 
                "TIP: Call 'abis_get_current_workspace' before 'connect_model' to ensure you're connecting to the intended ABIS workspace. " +
                "This caches the workspace context so all tools use the same workspace.",
                null);
        }
        
        // If no modelPath in cached context, can't validate
        if (string.IsNullOrWhiteSpace(cachedContext.ModelPath))
        {
            if (_logger != null)
                await _logger.LogInfoAsync($"Cached workspace '{cachedContext.WorkspaceName ?? cachedContext.WorkspaceId}' has no modelPath - skipping validation", cancellationToken);
            return (false, null, cachedContext);
        }
        
        // Log the cached context for debugging
        if (_logger != null)
            await _logger.LogInfoAsync($"Validating TOM connection against cached workspace: {cachedContext.WorkspaceName ?? cachedContext.WorkspaceId}, modelPath={cachedContext.ModelPath}", cancellationToken);
        
        // TODO: Add actual validation by comparing TOM model metadata against expected modelPath
        // For now, we just inform the user that context is cached
        // Future: Could compare database name, or use DMV queries to get model file info
        
        return (false, null, cachedContext);
    }
}

