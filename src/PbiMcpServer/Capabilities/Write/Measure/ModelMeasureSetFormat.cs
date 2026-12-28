using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Measure;

/// <summary>
/// measure_set_format tool - Sets or updates the format string for a measure
/// </summary>
public class ModelMeasureSetFormat : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    // Note: SafetyLayer removed - simplified to direct execution
    public ModelMeasureSetFormat(
        IModelOperations modelOperations,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public string Name => "model.measureSetFormat";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("table", out var tableElement))
            {
                throw new ArgumentException("Table name is required");
            }

            var tableName = tableElement.GetString();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new ArgumentException("Table name cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("name", out var nameElement))
            {
                throw new ArgumentException("Measure name is required");
            }

            var measureName = nameElement.GetString();
            if (string.IsNullOrWhiteSpace(measureName))
            {
                throw new ArgumentException("Measure name cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("formatString", out var formatElement)
                && !parameters.Value.TryGetProperty("format_string", out formatElement))
            {
                throw new ArgumentException("Format string is required");
            }

            var formatString = formatElement.GetString();

            if (_logger != null)
                await _logger.LogInfoAsync($"Setting format string for measure '{measureName}' in table '{tableName}'", cancellationToken);

            var model = _modelOperations.GetModel();

            if (!model.Tables.Contains(tableName))
            {
                var availableTables = string.Join(", ", model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>().Select(t => $"'{t.Name}'"));
                throw new InvalidOperationException(
                    $"Table '{tableName}' not found. Available tables: {availableTables}");
            }

            var table = model.Tables[tableName];

            if (!table.Measures.Contains(measureName))
            {
                throw new InvalidOperationException($"Measure '{measureName}' not found in table '{tableName}'");
            }

            var measure = table.Measures[measureName];
            var oldFormatString = measure.FormatString;

            // Direct execution - robustness kernel handles serialization and retries
            measure.FormatString = formatString;

            // Save changes
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Format string set successfully for measure '{measureName}'", cancellationToken);

            return new
            {
                success = true,
                table = tableName,
                measure = measureName,
                formatString = measure.FormatString,
                message = $"Format string set successfully for measure '{measureName}'"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to set format string: {ex.Message}", ex, cancellationToken);
            
            throw;
        }
    }
}

