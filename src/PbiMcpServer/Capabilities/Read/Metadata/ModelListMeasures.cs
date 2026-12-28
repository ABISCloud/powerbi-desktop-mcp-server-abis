using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// model.listMeasures capability - Lists all measures from the connected Power BI model
/// </summary>
public class ModelListMeasures : IMcpCapability
{
    private const int DefaultLimit = 500;
    private const int MaxLimit = 5000;

    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelListMeasures(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.listMeasures";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            var includeExpressions = false;
            string? tableFilter = null;
            var offset = 0;
            var limit = DefaultLimit;

            if (parameters.HasValue && parameters.Value.ValueKind == JsonValueKind.Object)
            {
                if (parameters.Value.TryGetProperty("includeExpressions", out var includeExpressionsProp) &&
                    (includeExpressionsProp.ValueKind == JsonValueKind.True || includeExpressionsProp.ValueKind == JsonValueKind.False))
                {
                    includeExpressions = includeExpressionsProp.GetBoolean();
                }

                if (parameters.Value.TryGetProperty("tableFilter", out var tableFilterProp) &&
                    tableFilterProp.ValueKind == JsonValueKind.String)
                {
                    tableFilter = tableFilterProp.GetString();
                }

                if (parameters.Value.TryGetProperty("offset", out var offsetProp) && offsetProp.ValueKind == JsonValueKind.Number)
                {
                    offset = offsetProp.GetInt32();
                }

                if (parameters.Value.TryGetProperty("limit", out var limitProp) && limitProp.ValueKind == JsonValueKind.Number)
                {
                    limit = limitProp.GetInt32();
                }
            }

            if (offset < 0)
            {
                return new
                {
                    success = false,
                    error = "Invalid parameter: offset must be >= 0."
                };
            }

            if (limit <= 0)
            {
                return new
                {
                    success = false,
                    error = "Invalid parameter: limit must be > 0."
                };
            }

            if (limit > MaxLimit)
                limit = MaxLimit;

            if (_logger != null)
                await _logger.LogInfoAsync("Listing all measures from Power BI model...", cancellationToken);

            // Get model metadata which includes all measures from all tables
            var metadata = _metadataProvider.GetModelMetadata();
            
            // Flatten all measures from all tables into a single list
            var filteredTables = metadata.Tables
                .Where(table => string.IsNullOrWhiteSpace(tableFilter) ||
                    table.Name.Contains(tableFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();

            var allMeasures = filteredTables
                .SelectMany(table => table.Measures
                    .Select(measure => new
                    {
                        Name = measure.Name,
                        Table = table.Name,
                        Expression = includeExpressions ? measure.Expression : null,
                        FormatString = measure.FormatString,
                        DisplayFolder = measure.DisplayFolder,
                        IsHidden = measure.IsHidden,
                        Description = measure.Description
                    }))
                .OrderBy(m => m.Table)
                .ThenBy(m => m.Name)
                .ToList();

            var pagedMeasures = allMeasures
                .Skip(offset)
                .Take(limit)
                .ToList();

            var result = new
            {
                measures = pagedMeasures,
                count = pagedMeasures.Count,
                totalCount = allMeasures.Count,
                offset,
                limit,
                includeExpressions,
                tableFilter,
                tables = filteredTables
                    .Where(t => t.Measures.Count > 0)
                    .Select(t => new
                    {
                        name = t.Name,
                        measureCount = t.Measures.Count
                    })
                    .ToList()
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Found {allMeasures.Count} measure(s), returned {pagedMeasures.Count} after pagination", cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to list measures: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to list measures: {ex.Message}", ex);
        }
    }
}
































