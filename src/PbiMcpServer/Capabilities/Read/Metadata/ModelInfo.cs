using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// model.info capability - Returns server and database information
/// </summary>
public class ModelInfo : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelInfo(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.info";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Getting Power BI model information...", cancellationToken);
            
            var info = _metadataProvider.GetServerInfo();
            
            if (_logger != null)
                await _logger.LogInfoAsync($"Server: {info.Server}, Databases: {string.Join(", ", info.Databases)}, Connected: {info.Connected}", cancellationToken);
            
            return info;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to get server info: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to get server info: {ex.Message}", ex);
        }
    }
}

