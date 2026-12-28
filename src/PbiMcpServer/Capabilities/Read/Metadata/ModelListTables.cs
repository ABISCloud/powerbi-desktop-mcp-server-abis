using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// list_tables tool - Returns metadata for all tables
/// </summary>
public class ModelListTables : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelListTables(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.listTables";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Listing all tables from Power BI model...", cancellationToken);

            var metadata = _metadataProvider.GetModelMetadata();
            
            var tables = metadata.Tables
                .Select(table => new
                {
                    name = table.Name,
                    columns = table.Columns.Count,
                    measures = table.Measures.Count,
                    isHidden = table.IsHidden,
                    description = table.Description
                })
                .OrderBy(t => t.name)
                .ToList();

            var result = new
            {
                tables = tables,
                count = tables.Count
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Found {tables.Count} table(s)", cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to list tables: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to list tables: {ex.Message}", ex);
        }
    }
}
































