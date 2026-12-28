using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// get_measure tool - Returns the full definition of a single measure
/// </summary>
public class ModelGetMeasure : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelGetMeasure(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.getMeasure";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            string? measureName = null;
            string? tableName = null;
            
            if (parameters.HasValue && parameters.Value.ValueKind == JsonValueKind.Object)
            {
                if (parameters.Value.TryGetProperty("name", out var nameElement))
                {
                    measureName = nameElement.GetString();
                }
                if (parameters.Value.TryGetProperty("table", out var tableElement))
                {
                    tableName = tableElement.GetString();
                }
            }

            if (string.IsNullOrWhiteSpace(measureName))
            {
                throw new ArgumentException("Measure name is required. Provide 'name' parameter.");
            }

            if (_logger != null)
            {
                var logMsg = tableName != null 
                    ? $"Getting measure '{measureName}' from table '{tableName}'..."
                    : $"Getting measure '{measureName}'...";
                await _logger.LogInfoAsync(logMsg, cancellationToken);
            }

            var metadata = _metadataProvider.GetModelMetadata();
            
            MeasureMetadata? measure = null;
            
            if (!string.IsNullOrWhiteSpace(tableName))
            {
                // Search in specific table
                var table = metadata.Tables.FirstOrDefault(t => t.Name.Equals(tableName, StringComparison.OrdinalIgnoreCase));
                if (table == null)
                {
                    throw new InvalidOperationException($"Table '{tableName}' not found in the model.");
                }
                
                measure = table.Measures.FirstOrDefault(m => m.Name.Equals(measureName, StringComparison.OrdinalIgnoreCase));
                if (measure == null)
                {
                    throw new InvalidOperationException($"Measure '{measureName}' not found in table '{tableName}'.");
                }
            }
            else
            {
                // Search across all tables
                foreach (var table in metadata.Tables)
                {
                    measure = table.Measures.FirstOrDefault(m => m.Name.Equals(measureName, StringComparison.OrdinalIgnoreCase));
                    if (measure != null)
                    {
                        tableName = table.Name;
                        break;
                    }
                }
                
                if (measure == null)
                {
                    throw new InvalidOperationException($"Measure '{measureName}' not found in the model.");
                }
            }

            var result = new
            {
                name = measure.Name,
                table = tableName,
                expression = measure.Expression,
                formatString = measure.FormatString,
                displayFolder = measure.DisplayFolder,
                isHidden = measure.IsHidden,
                description = measure.Description
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Found measure '{measureName}' in table '{tableName}'", cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to get measure: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to get measure: {ex.Message}", ex);
        }
    }
}
































