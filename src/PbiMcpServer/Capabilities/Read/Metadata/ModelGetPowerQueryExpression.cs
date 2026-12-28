using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// get_powerquery_expression tool - Returns M expression for a specific table
/// </summary>
public class ModelGetPowerQueryExpression : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelGetPowerQueryExpression(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.getPowerQueryExpression";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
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

            if (_logger != null)
                await _logger.LogInfoAsync($"Getting Power Query expression for table '{tableName}'...", cancellationToken);

            var metadata = _metadataProvider.GetModelMetadata();
            
            // Find the table
            var table = metadata.Tables.FirstOrDefault(t => 
                string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase));

            if (table == null)
            {
                return new
                {
                    table = tableName,
                    hasExpression = false,
                    error = "Table not found"
                };
            }

            // Get M expressions from partitions
            var mExpressions = table.Partitions
                .Where(p => !string.IsNullOrWhiteSpace(p.MExpression))
                .Select(p => p.MExpression!)
                .Distinct()
                .ToList();

            if (!mExpressions.Any())
            {
                return new
                {
                    table = tableName,
                    hasExpression = false,
                    error = "Table has no M expression (may be a calculated table or imported table)"
                };
            }

            // Determine source type
            var sourceType = "Mashup";
            if (table.Partitions.Any(p => p.SourceType?.Contains("Calculated", StringComparison.OrdinalIgnoreCase) == true))
            {
                sourceType = "CalculatedPartitionSource";
            }

            var result = new
            {
                table = tableName,
                expression = mExpressions.First(),
                hasExpression = true,
                sourceType = sourceType
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Found M expression for table '{tableName}'", cancellationToken);

            return result;
        }
        catch (ArgumentException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to get Power Query expression: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to get Power Query expression: {ex.Message}", ex);
        }
    }
}







