using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// list_columns tool - Lists columns for a given table
/// </summary>
public class ModelListColumns : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelListColumns(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.listColumns";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            string? tableName = null;
            
            if (parameters.HasValue && parameters.Value.ValueKind == JsonValueKind.Object)
            {
                if (parameters.Value.TryGetProperty("table", out var tableElement))
                {
                    tableName = tableElement.GetString();
                }
            }

            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new ArgumentException("Table name is required. Provide 'table' parameter.");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Listing columns for table '{tableName}'...", cancellationToken);

            var metadata = _metadataProvider.GetModelMetadata();
            
            var table = metadata.Tables.FirstOrDefault(t => t.Name.Equals(tableName, StringComparison.OrdinalIgnoreCase));
            if (table == null)
            {
                throw new InvalidOperationException($"Table '{tableName}' not found in the model.");
            }

            var columns = table.Columns
                .Select(col => new
                {
                    name = col.Name,
                    dataType = col.DataType,
                    isKey = col.IsKey,
                    isHidden = col.IsHidden,
                    sortByColumn = col.SortByColumn,
                    description = col.Description,
                    expression = col.Expression
                })
                .OrderBy(c => c.name)
                .ToList();

            var result = new
            {
                table = table.Name,
                columns = columns,
                count = columns.Count
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Found {columns.Count} column(s) in table '{tableName}'", cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to list columns: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to list columns: {ex.Message}", ex);
        }
    }
}
































