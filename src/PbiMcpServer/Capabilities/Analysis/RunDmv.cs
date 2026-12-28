using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Analysis;

namespace PbiMcpServer.Capabilities.Analysis;

/// <summary>
/// run_dmv capability - Executes DMV (Dynamic Management View) queries against the connected Power BI model.
/// DMV queries provide access to VertiPaq storage statistics, memory usage, and model metadata.
/// </summary>
public class RunDmv : IMcpCapability
{
    private const int DefaultMaxRows = 5000;
    private const int MaxAllowedRows = 50000;

    private readonly DmvQueryService _dmvService;
    private readonly FileLogger? _logger;

    public RunDmv(DmvQueryService dmvService, FileLogger? logger = null)
    {
        _dmvService = dmvService ?? throw new ArgumentNullException(nameof(dmvService));
        _logger = logger;
    }

    public string Name => "model.runDmv";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        string? query = null;
        string? preset = null;
        var maxRows = DefaultMaxRows;

        if (parameters.HasValue)
        {
            if (parameters.Value.TryGetProperty("query", out var queryProp) && queryProp.ValueKind == JsonValueKind.String)
                query = queryProp.GetString();

            if (parameters.Value.TryGetProperty("preset", out var presetProp) && presetProp.ValueKind == JsonValueKind.String)
                preset = presetProp.GetString();

            if (parameters.Value.TryGetProperty("maxRows", out var maxRowsProp) && maxRowsProp.ValueKind == JsonValueKind.Number)
                maxRows = maxRowsProp.GetInt32();
        }

        if (maxRows <= 0)
        {
            return new
            {
                success = false,
                error = "Invalid parameter: maxRows must be greater than 0."
            };
        }

        if (maxRows > MaxAllowedRows)
            maxRows = MaxAllowedRows;

        // If preset is specified, use predefined query
        if (!string.IsNullOrEmpty(preset))
        {
            query = GetPresetQuery(preset);
            if (query == null)
            {
                return new
                {
                    success = false,
                    error = $"Unknown preset: '{preset}'. Available presets: tables, columns, model_summary, relationships, segments, tm_tables, tm_columns, tm_measures, tm_relationships, tm_partitions"
                };
            }
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return new
            {
                success = false,
                error = "Either 'query' or 'preset' parameter is required.",
                available_presets = new[] 
                { 
                    "tables", "columns", "model_summary", "relationships", "segments",
                    "tm_tables", "tm_columns", "tm_measures", "tm_relationships", "tm_partitions"
                },
                example_queries = new[]
                {
                    "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES",
                    "SELECT * FROM $SYSTEM.TMSCHEMA_MEASURES",
                    "SELECT * FROM $SYSTEM.TMSCHEMA_COLUMNS"
                },
                note = "Power BI Desktop's local AS does NOT support ORDER BY, WHERE, or TOP in DMV queries. Use 'SELECT *' queries only - specific column selection may fail if columns don't exist in Desktop's limited DMV schema."
            };
        }

        if (_logger != null)
            await _logger.LogInfoAsync($"[RunDmv] Executing DMV query (preset={preset ?? "custom"})", cancellationToken);

        try
        {
            // Handle special preset for model_summary that combines multiple queries
            if (preset == "model_summary")
            {
                var summary = await _dmvService.GetModelSummaryAsync(cancellationToken);
                return new
                {
                    success = true,
                    preset = "model_summary",
                    model_summary = new
                    {
                        total_tables = summary.TotalTables,
                        total_columns = summary.TotalColumns,
                        total_rows = summary.TotalRows,
                        total_size_mb = Math.Round(summary.TotalSizeMb, 2),
                        total_dictionary_size_mb = Math.Round(summary.TotalDictionarySize / (1024.0 * 1024.0), 2)
                    },
                    tables = summary.Tables.Select(t => new
                    {
                        table_name = t.TableName,
                        row_count = t.RowCount,
                        size_mb = Math.Round(t.SizeMb, 2),
                        dictionary_size_kb = Math.Round(t.DictionarySize / 1024.0, 1)
                    }).ToList(),
                    note = "Real VertiPaq storage statistics from DMV queries"
                };
            }

            // Execute custom or preset query
            var allResults = await _dmvService.ExecuteQueryAsDictionaryAsync(query, cancellationToken);
            var results = allResults.Take(maxRows).ToList();
            var isTruncated = allResults.Count > maxRows;

            return new
            {
                success = true,
                query = query.Length > 200 ? query.Substring(0, 200) + "..." : query,
                row_count = results.Count,
                total_row_count = allResults.Count,
                truncated = isTruncated,
                results = results,
                note = "Raw DMV query results"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"[RunDmv] Query failed: {ex.Message}", ex, cancellationToken);

            return new
            {
                success = false,
                error = ex.Message,
                query = query?.Length > 200 ? query.Substring(0, 200) + "..." : query
            };
        }
    }

    private static string? GetPresetQuery(string preset)
    {
        // IMPORTANT: Power BI Desktop's local AS does NOT support ORDER BY, WHERE, or TOP in DMV queries!
        // Microsoft docs show these as supported, but that's for full SSAS/Azure AS only.
        // Use simple SELECT * FROM $SYSTEM.<rowset> syntax only.
        return preset.ToLowerInvariant() switch
        {
            // VertiPaq Storage DMVs (DISCOVER_*)
            // NOTE: Power BI Desktop's local AS does NOT have DICTIONARY_SIZE/USED_SIZE columns in DISCOVER_STORAGE_TABLES
            // Use SELECT * to get whatever columns are available, then aggregate from column-level data
            "tables" => "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES",

            "columns" => "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLE_COLUMNS",

            "relationships" => "SELECT * FROM $SYSTEM.MDSCHEMA_MEASUREGROUP_DIMENSIONS",

            "segments" => "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLE_COLUMN_SEGMENTS",

            "model_summary" => "SPECIAL_PRESET", // Handled separately

            // Tabular Model Schema DMVs (TMSCHEMA_*) - Per MS-SSAS-T protocol
            "tm_tables" => "SELECT * FROM $SYSTEM.TMSCHEMA_TABLES",

            "tm_columns" => "SELECT * FROM $SYSTEM.TMSCHEMA_COLUMNS",

            "tm_measures" => "SELECT * FROM $SYSTEM.TMSCHEMA_MEASURES",

            "tm_relationships" => "SELECT * FROM $SYSTEM.TMSCHEMA_RELATIONSHIPS",

            "tm_partitions" => "SELECT * FROM $SYSTEM.TMSCHEMA_PARTITIONS",

            _ => null
        };
    }
}

