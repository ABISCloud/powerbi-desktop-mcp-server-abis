using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// list_capabilities tool - Returns a comprehensive list of all available MCP capabilities
/// </summary>
public class ModelListCapabilities : IMcpCapability
{
    private readonly CapabilityMetadataService _metadataService;
    private readonly FileLogger? _logger;

    public ModelListCapabilities(CapabilityMetadataService metadataService, FileLogger? logger = null)
    {
        _metadataService = metadataService;
        _logger = logger;
    }

    public string Name => "model.listCapabilities";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Listing all available MCP capabilities...", cancellationToken);

            string? category = null;
            string? status = null;

            if (parameters.HasValue && parameters.Value.ValueKind == JsonValueKind.Object)
            {
                var paramsObj = parameters.Value;
                
                if (paramsObj.TryGetProperty("category", out var categoryElement))
                {
                    category = categoryElement.GetString();
                }
                
                if (paramsObj.TryGetProperty("status", out var statusElement))
                {
                    status = statusElement.GetString();
                }
            }

            var result = _metadataService.GetCapabilities(category, status);

            if (_logger != null)
            {
                var filterInfo = string.Empty;
                if (!string.IsNullOrEmpty(category) || !string.IsNullOrEmpty(status))
                {
                    var filters = new List<string>();
                    if (!string.IsNullOrEmpty(category)) filters.Add($"category={category}");
                    if (!string.IsNullOrEmpty(status)) filters.Add($"status={status}");
                    filterInfo = $" (filtered: {string.Join(", ", filters)})";
                }
                await _logger.LogInfoAsync($"Returning {result.Capabilities.Count} capability(ies){filterInfo}", cancellationToken);
            }

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to list capabilities: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to list capabilities: {ex.Message}", ex);
        }
    }
}

