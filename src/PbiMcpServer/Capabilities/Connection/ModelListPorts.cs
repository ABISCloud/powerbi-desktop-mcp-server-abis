using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Connection;

/// <summary>
/// model.listPorts capability - Lists all available Power BI Desktop Analysis Services instances
/// </summary>
public class ModelListPorts : IMcpCapability
{
    private readonly PortDiscoveryService _portDiscovery;
    private readonly FileLogger? _logger;

    public ModelListPorts(PortDiscoveryService portDiscovery, FileLogger? logger = null)
    {
        _portDiscovery = portDiscovery;
        _logger = logger;
    }

    public string Name => "model.listPorts";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Listing Power BI Desktop instances...", cancellationToken);
            
            var ports = _portDiscovery.GetAllPortInfo();
            
            if (_logger != null)
                await _logger.LogInfoAsync($"Found {ports.Count} Power BI Desktop instance(s)", cancellationToken);
            
            return new
            {
                ports = ports,
                count = ports.Count
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to list ports: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to list ports: {ex.Message}", ex);
        }
    }
}

