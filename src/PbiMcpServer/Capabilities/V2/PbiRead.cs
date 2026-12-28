using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.V2;

public sealed class PbiRead : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly DmvQueryService _dmvQueryService;
    private readonly TomMetadataProvider _metadataProvider;
    private readonly ModelStateCache _stateCache;
    private readonly FileLogger? _logger;

    public PbiRead(
        IModelOperations modelOperations,
        DmvQueryService dmvQueryService,
        TomMetadataProvider metadataProvider,
        ModelStateCache stateCache,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _dmvQueryService = dmvQueryService;
        _metadataProvider = metadataProvider;
        _stateCache = stateCache;
        _logger = logger;
    }

    public string Name => "pbi.read";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var scope = "all";
        string? filterTable = null;
        string? filterName = null;
        string? filterPattern = null;
        string? dmvPreset = null;
        if (parameters.HasValue && parameters.Value.ValueKind == JsonValueKind.Object)
        {
            if (parameters.Value.TryGetProperty("scope", out var scopeProp) && scopeProp.ValueKind == JsonValueKind.String)
            {
                scope = scopeProp.GetString() ?? "all";
            }

            if (parameters.Value.TryGetProperty("filter", out var filterProp) && filterProp.ValueKind == JsonValueKind.Object)
            {
                if (filterProp.TryGetProperty("table", out var tableProp) && tableProp.ValueKind == JsonValueKind.String)
                {
                    filterTable = tableProp.GetString();
                    if (!string.IsNullOrWhiteSpace(filterTable))
                    {
                        filterTable = filterTable.Trim();
                    }
                }

                if (filterProp.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
                {
                    filterName = nameProp.GetString();
                }

                if (filterProp.TryGetProperty("namePattern", out var patternProp) && patternProp.ValueKind == JsonValueKind.String)
                {
                    filterPattern = patternProp.GetString();
                }
            }

            if (parameters.Value.TryGetProperty("dmvPreset", out var dmvPresetProp) && dmvPresetProp.ValueKind == JsonValueKind.String)
            {
                dmvPreset = dmvPresetProp.GetString();
            }
        }

        _modelOperations.RefreshModel();
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        _stateCache.Invalidate();
        var snapshot = _stateCache.GetSnapshot(forceRefresh: true);
        var pendingTables = GetPendingTables(snapshot);

        object data = scope.ToLowerInvariant() switch
        {
            "all" => new
            {
                tables = BuildTables(model),
                columns = BuildColumns(model, filterTable, filterName, filterPattern),
                relationships = BuildRelationships(model, filterName, filterPattern),
                measures = BuildMeasures(model, filterTable, filterName, filterPattern),
                health = await BuildHealthAsync(cancellationToken)
            },
            "tables" => BuildTables(model),
            "columns" => BuildColumns(model, filterTable, filterName, filterPattern),
            "relationships" => BuildRelationships(model, filterName, filterPattern),
            "measures" => BuildMeasures(model, filterTable, filterName, filterPattern),
            "m_expression" => BuildMExpression(model, filterTable),
            "health" => await BuildHealthAsync(cancellationToken),
            "raw_dmv" => await BuildRawDmvAsync(dmvPreset, cancellationToken),
            _ => throw new ArgumentException($"Unsupported pbi_read scope '{scope}'.")
        };

        if (_logger != null)
        {
            await _logger.LogInfoAsync($"pbi_read scope='{scope}' completed.", cancellationToken);
        }

        return new
        {
            scope,
            data,
            meta = new
            {
                schemaState = pendingTables.Count > 0 ? "pending_tables_present" : "all_materialized",
                pendingTables,
                fetchedAt = DateTime.UtcNow.ToString("O")
            }
        };
    }

    private static List<string> GetPendingTables(ModelStateSnapshot snapshot)
    {
        return snapshot.TablesByName.Values
            .Where(table => table.Columns.Cast<Column>().Count(c => !c.Name.StartsWith("RowNumber", StringComparison.OrdinalIgnoreCase)) == 0)
            .Select(t => t.Name)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<object> BuildTables(Model model)
    {
        return model.Tables.Cast<Table>()
            .OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Select(table =>
            {
                var userColumns = table.Columns.Cast<Column>()
                    .Where(c => !c.Name.StartsWith("RowNumber", StringComparison.OrdinalIgnoreCase))
                    .ToList();
                var schemaMaterialized = userColumns.Count > 0;
                var storageMode = table.Partitions.Count > 0 ? table.Partitions[0].Mode.ToString() : "Import";

                return (object)new
                {
                    name = table.Name,
                    tomId = GetNumericTomId(table),
                    description = table.Description,
                    isHidden = table.IsHidden,
                    columnCount = userColumns.Count,
                    measureCount = table.Measures.Count,
                    partitionCount = table.Partitions.Count,
                    schemaMaterialized,
                    storageMode,
                    rowCount = (long?)null
                };
            })
            .ToList();
    }

    private static List<object> BuildColumns(Model model, string? tableFilter, string? nameFilter, string? namePattern)
    {
        var regex = !string.IsNullOrWhiteSpace(namePattern) ? new Regex(namePattern, RegexOptions.IgnoreCase) : null;
        var results = new List<object>();
        foreach (var table in model.Tables.Cast<Table>())
        {
            if (!string.IsNullOrWhiteSpace(tableFilter) &&
                !table.Name.Equals(tableFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var column in table.Columns.Cast<Column>())
            {
                if (!MatchesFilter(column.Name, nameFilter, regex))
                {
                    continue;
                }

                results.Add(new
                {
                    table = table.Name,
                    name = column.Name,
                    dataType = column.DataType.ToString(),
                    isHidden = column.IsHidden,
                    isKey = column.IsKey,
                    description = column.Description
                });
            }
        }

        return results;
    }

    private static List<object> BuildMeasures(Model model, string? tableFilter, string? nameFilter, string? namePattern)
    {
        var regex = !string.IsNullOrWhiteSpace(namePattern) ? new Regex(namePattern, RegexOptions.IgnoreCase) : null;
        var results = new List<object>();
        foreach (var table in model.Tables.Cast<Table>())
        {
            if (!string.IsNullOrWhiteSpace(tableFilter) &&
                !table.Name.Equals(tableFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var measure in table.Measures.Cast<Measure>())
            {
                if (!MatchesFilter(measure.Name, nameFilter, regex))
                {
                    continue;
                }

                results.Add(new
                {
                    table = table.Name,
                    name = measure.Name,
                    expression = measure.Expression,
                    formatString = measure.FormatString,
                    displayFolder = measure.DisplayFolder,
                    isHidden = measure.IsHidden,
                    description = measure.Description
                });
            }
        }

        return results;
    }

    private static List<object> BuildRelationships(Model model, string? nameFilter, string? namePattern)
    {
        var regex = !string.IsNullOrWhiteSpace(namePattern) ? new Regex(namePattern, RegexOptions.IgnoreCase) : null;
        return model.Relationships.Cast<SingleColumnRelationship>()
            .Where(rel => MatchesFilter(rel.Name ?? string.Empty, nameFilter, regex))
            .Select(rel => (object)new
            {
                name = rel.Name,
                fromTable = rel.FromTable?.Name,
                fromColumn = rel.FromColumn?.Name,
                toTable = rel.ToTable?.Name,
                toColumn = rel.ToColumn?.Name,
                isActive = rel.IsActive
            })
            .ToList();
    }

    private static object BuildMExpression(Model model, string? tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
        {
            throw new ArgumentException("scope 'm_expression' requires filter.table.");
        }

        var table = model.Tables.Cast<Table>()
            .FirstOrDefault(t => t.Name.Equals(tableName, StringComparison.OrdinalIgnoreCase));
        if (table == null)
        {
            var availableTables = string.Join(
                ", ",
                model.Tables.Cast<Table>()
                    .Select(t => $"'{t.Name}'")
                    .OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            throw new InvalidOperationException($"Table '{tableName}' not found. Available tables: {availableTables}");
        }

        var partition = table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>()
            .FirstOrDefault(p => p.Source is MPartitionSource);
        if (partition?.Source is not MPartitionSource mSource)
        {
            throw new InvalidOperationException($"Table '{tableName}' does not have an M expression.");
        }

        return new
        {
            table = table.Name,
            partition = partition.Name,
            expression = mSource.Expression
        };
    }

    private async Task<object> BuildHealthAsync(CancellationToken cancellationToken)
    {
        var model = _modelOperations.GetModel();
        var bpaViolations = model.Tables.Cast<Table>()
            .SelectMany(table => table.Columns.Cast<Column>()
                .Where(c => string.IsNullOrWhiteSpace(c.Description))
                .Select(c => $"Missing description: {table.Name}[{c.Name}]"))
            .Take(50)
            .ToList();

        var score = Math.Max(0, 100 - bpaViolations.Count);
        var grade = score switch
        {
            >= 90 => "A",
            >= 80 => "B",
            >= 70 => "C",
            >= 60 => "D",
            _ => "F"
        };

        await Task.CompletedTask;
        return new
        {
            bpaScore = score,
            letterGrade = grade,
            violations = bpaViolations,
            modelSizeMB = 0d,
            datasetSizeMB = 0d
        };
    }

    private async Task<object> BuildRawDmvAsync(string? preset, CancellationToken cancellationToken)
    {
        var dmvQuery = preset?.ToLowerInvariant() switch
        {
            null or "" => "SELECT * FROM $SYSTEM.TMSCHEMA_TABLES",
            "tm_columns" => "SELECT * FROM $SYSTEM.TMSCHEMA_COLUMNS",
            "tm_relationships" => "SELECT * FROM $SYSTEM.TMSCHEMA_RELATIONSHIPS",
            "tm_measures" => "SELECT * FROM $SYSTEM.TMSCHEMA_MEASURES",
            _ => "SELECT * FROM $SYSTEM.TMSCHEMA_TABLES"
        };

        var rows = await _dmvQueryService.ExecuteQueryAsDictionaryAsync(dmvQuery, cancellationToken);
        return new
        {
            preset = preset ?? "tm_tables",
            query = dmvQuery,
            rows
        };
    }

    private static bool MatchesFilter(string value, string? exact, Regex? regex)
    {
        if (!string.IsNullOrWhiteSpace(exact) &&
            !value.Equals(exact, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (regex != null && !regex.IsMatch(value))
        {
            return false;
        }

        return true;
    }

    private static int? GetNumericTomId(MetadataObject obj)
    {
        var idProperty = obj.GetType().GetProperty("ID") ?? obj.GetType().GetProperty("ObjectID");
        var idValue = idProperty?.GetValue(obj);
        if (idValue == null)
        {
            return null;
        }

        if (idValue is int intValue)
        {
            return intValue;
        }

        if (int.TryParse(idValue.ToString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }
}
