using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// get_descriptions tool - Retrieves descriptions for tables, columns, and measures
/// </summary>
public class ModelGetDescriptions : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelGetDescriptions(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.getDescriptions";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Getting descriptions from Power BI model...", cancellationToken);

            var metadata = _metadataProvider.GetModelMetadata();
            
            // Extract table descriptions
            var tableDescriptions = metadata.Tables
                .Where(t => !string.IsNullOrWhiteSpace(t.Description))
                .ToDictionary(t => t.Name, t => t.Description!);
            
            // Extract column descriptions
            var columnDescriptions = new Dictionary<string, string>();
            foreach (var table in metadata.Tables)
            {
                foreach (var column in table.Columns)
                {
                    if (!string.IsNullOrWhiteSpace(column.Description))
                    {
                        columnDescriptions[$"{table.Name}[{column.Name}]"] = column.Description;
                    }
                }
            }
            
            // Extract measure descriptions
            var measureDescriptions = new Dictionary<string, string>();
            foreach (var table in metadata.Tables)
            {
                foreach (var measure in table.Measures)
                {
                    if (!string.IsNullOrWhiteSpace(measure.Description))
                    {
                        measureDescriptions[measure.Name] = measure.Description;
                    }
                }
            }

            var result = new
            {
                tables = tableDescriptions,
                columns = columnDescriptions,
                measures = measureDescriptions
            };

            if (_logger != null)
            {
                await _logger.LogInfoAsync(
                    $"Found {tableDescriptions.Count} table(s), {columnDescriptions.Count} column(s), {measureDescriptions.Count} measure(s) with descriptions",
                    cancellationToken);
            }

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to get descriptions: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to get descriptions: {ex.Message}", ex);
        }
    }
}
































