using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Connection;

/// <summary>
/// model.testConnection capability - Tests the connection to Power BI Desktop Analysis Services instance.
/// Returns connection status and details.
/// </summary>
public class ModelTestConnection : IMcpCapability
{
    private readonly TomConnectionManager _connectionManager;
    private readonly FileLogger? _logger;

    public ModelTestConnection(TomConnectionManager connectionManager, FileLogger? logger = null)
    {
        _connectionManager = connectionManager;
        _logger = logger;
    }

    public string Name => "model.testConnection";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Testing Power BI Desktop connection...", cancellationToken);

            var isConnected = _connectionManager.TestConnection();
            string? server = null;
            string? error = null;
            List<string> databases = new();

            if (isConnected)
            {
                try
                {
                    var serverInstance = _connectionManager.GetServer();
                    server = _connectionManager.ConnectionString ?? "unknown";
                    
                    if (serverInstance.Connected && serverInstance.Databases.Count > 0)
                    {
                        databases = serverInstance.Databases.Cast<Microsoft.AnalysisServices.Tabular.Database>()
                            .Select(d => d.Name)
                            .ToList();
                    }
                }
                catch (Exception ex)
                {
                    error = $"Connection test passed but failed to retrieve details: {ex.Message}";
                    if (_logger != null)
                        await _logger.LogWarningAsync(error, cancellationToken);
                }
            }
            else
            {
                error = "Connection test failed. Server is not connected. Use 'connect_model' to establish a connection.";
            }

            var result = new TestConnectionResponse
            {
                Connected = isConnected,
                Server = server ?? string.Empty,
                Databases = databases,
                Message = isConnected 
                    ? $"Connection is active. Server: {server}, Databases: {string.Join(", ", databases)}"
                    : "Connection is not active. Use 'connect_model' to establish a connection.",
                Error = error
            };

            if (_logger != null)
            {
                if (isConnected)
                    await _logger.LogInfoAsync($"Connection test successful: Server={server}, Databases={string.Join(", ", databases)}", cancellationToken);
                else
                    await _logger.LogWarningAsync("Connection test failed: Server is not connected", cancellationToken);
            }

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to test connection: {ex.Message}", ex, cancellationToken);
            
            return new TestConnectionResponse
            {
                Connected = false,
                Server = string.Empty,
                Databases = new List<string>(),
                Message = $"Connection test failed: {ex.Message}",
                Error = ex.Message
            };
        }
    }
}

/// <summary>
/// Response for test connection operation
/// </summary>
public class TestConnectionResponse
{
    public bool Connected { get; set; }
    public string Server { get; set; } = string.Empty;
    public List<string> Databases { get; set; } = new();
    public string Message { get; set; } = string.Empty;
    public string? Error { get; set; }
}

