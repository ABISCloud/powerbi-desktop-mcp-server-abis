using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// get_format_strings tool - Retrieves formatting metadata for measures and columns
/// </summary>
public class ModelGetFormatStrings : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelGetFormatStrings(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.getFormatStrings";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Getting format strings from Power BI model...", cancellationToken);

            var metadata = _metadataProvider.GetModelMetadata();
            
            // Extract measure format strings
            var measureFormats = new Dictionary<string, string>();
            foreach (var table in metadata.Tables)
            {
                foreach (var measure in table.Measures)
                {
                    if (!string.IsNullOrWhiteSpace(measure.FormatString))
                    {
                        measureFormats[measure.Name] = measure.FormatString;
                    }
                }
            }
            
            // Note: Column format strings are not directly available in TOM metadata
            // They are typically set at the model level or through DAX expressions
            // For now, we'll return an empty dictionary for columns
            // This can be extended if format information becomes available
            var columnFormats = new Dictionary<string, string>();

            var result = new
            {
                measures = measureFormats,
                columns = columnFormats
            };

            if (_logger != null)
            {
                await _logger.LogInfoAsync(
                    $"Found {measureFormats.Count} measure(s) and {columnFormats.Count} column(s) with format strings",
                    cancellationToken);
            }

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to get format strings: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to get format strings: {ex.Message}", ex);
        }
    }
}
































