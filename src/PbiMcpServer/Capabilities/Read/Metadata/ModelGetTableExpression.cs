using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// get_table_expression tool - Returns the DAX expression of a calculated table
/// </summary>
public class ModelGetTableExpression : IMcpCapability
{
    private readonly TomConnectionManager _connectionManager;
    private readonly FileLogger? _logger;

    public ModelGetTableExpression(TomConnectionManager connectionManager, FileLogger? logger = null)
    {
        _connectionManager = connectionManager;
        _logger = logger;
    }

    public string Name => "model.getTableExpression";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("table", out var tableElement))
            {
                throw new ArgumentException("Table name is required. Provide 'table' parameter.");
            }

            var tableName = tableElement.GetString();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new ArgumentException("Table name cannot be empty");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Getting table expression for table '{tableName}'...", cancellationToken);

            var server = _connectionManager.GetServer();
            if (server == null || !server.Connected)
            {
                throw new InvalidOperationException("Not connected to Power BI Desktop. Use 'connect_model' first.");
            }

            var database = server.Databases[0];
            var model = database.Model;

            if (!model.Tables.Contains(tableName))
            {
                throw new InvalidOperationException($"Table '{tableName}' not found in the model.");
            }

            var table = model.Tables[tableName];

            // Check if table has calculated partition source
            CalculatedPartitionSource? calculatedSource = null;
            string? partitionName = null;

            foreach (var partition in table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
            {
                if (partition.Source is CalculatedPartitionSource cSource)
                {
                    calculatedSource = cSource;
                    partitionName = partition.Name;
                    break;
                }
            }

            if (calculatedSource == null)
            {
                // Check if table has any partitions at all
                if (!table.Partitions.Any())
                {
                    throw new InvalidOperationException(
                        $"Table '{tableName}' has no partitions. This may not be a calculated table.");
                }

                // Check partition source types
                var sourceTypes = table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>()
                    .Select(p => p.Source?.GetType().Name ?? "null")
                    .Distinct()
                    .ToList();

                throw new InvalidOperationException(
                    $"Table '{tableName}' is not a calculated table. " +
                    $"Partition source types: {string.Join(", ", sourceTypes)}. " +
                    $"Only tables with CalculatedPartitionSource have DAX expressions.");
            }

            var expression = calculatedSource.Expression ?? string.Empty;

            var result = new
            {
                table = tableName,
                partition = partitionName,
                expression = expression,
                isCalculated = true,
                sourceType = "CalculatedPartitionSource"
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Found table expression for '{tableName}' (length: {expression.Length} chars)", cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to get table expression: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to get table expression: {ex.Message}", ex);
        }
    }
}

