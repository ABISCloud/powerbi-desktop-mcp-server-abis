using System.Text.Json;
using Microsoft.AnalysisServices;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.PowerQuery;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.V2;

public sealed class PbiWriteTable : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly ModelStateCache _stateCache;
    private readonly AbisWriteRulesValidator _validator;
    private readonly IPartitionService? _partitionService;
    private readonly PowerQuerySchemaMaterializationWaiter _schemaWaiter;
    private readonly FileLogger? _logger;

    public PbiWriteTable(
        IModelOperations modelOperations,
        ModelStateCache stateCache,
        AbisWriteRulesValidator validator,
        IPartitionService? partitionService = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _stateCache = stateCache;
        _validator = validator;
        _partitionService = partitionService;
        _schemaWaiter = new PowerQuerySchemaMaterializationWaiter(modelOperations, logger);
        _logger = logger;
    }

    public string Name => "pbi.writeTable";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || parameters.Value.ValueKind != JsonValueKind.Object)
        {
            return Error("InvalidArgument", "Request body is required.", "Provide name and action in pbi_write_table.");
        }

        var root = parameters.Value;
        var tableName = ReadString(root, "name");
        if (string.IsNullOrWhiteSpace(tableName))
        {
            return Error("InvalidArgument", "Table name is required.", "Set parameter 'name'.");
        }

        var action = (ReadString(root, "action") ?? "upsert").ToLowerInvariant();
        return action switch
        {
            "upsert" => await HandleUpsertAsync(tableName, root, cancellationToken),
            "delete" => await HandleDeleteAsync(tableName, cancellationToken),
            "rename" => await HandleRenameAsync(tableName, root, cancellationToken),
            _ => Error("InvalidArgument", $"Unsupported action '{action}'.", "Use action: upsert, delete, or rename.")
        };
    }

    private async Task<object> HandleUpsertAsync(string tableName, JsonElement root, CancellationToken cancellationToken)
    {
        var snapshot = _stateCache.GetSnapshot(forceRefresh: true);
        var exists = snapshot.TablesByName.TryGetValue(tableName, out var existingTable);
        var mExpression = ReadString(root, "mExpression");
        // Default process to false to avoid synchronous data-load timeouts.
        // Callers that want immediate refresh must pass process:true explicitly.
        // Recommended pattern: create with process:false, then call model_refresh separately.
        var process = ReadBool(root, "process", false);

        var validation = ValidateM(tableName, root, mExpression, snapshot);
        if (validation.Errors.Count > 0)
        {
            return BuildResult(false, tableName, exists ? existingTable : null, "no_change", validation, ErrorEnvelope(
                "ValidationFailed",
                "M validation failed before TOM submit.",
                "Fix validationErrors and retry pbi_write_table."
            ));
        }

        if (exists)
        {
            var schemaMaterialized = HasMaterializedSchema(existingTable!);
            if (!schemaMaterialized)
            {
                return BuildResult(false, tableName, existingTable!, "no_change", validation, ErrorEnvelope(
                    "SchemaNotMaterialized",
                    $"Table '{tableName}' schema is pending.",
                    "Open Power Query in Power BI Desktop and run Close & Apply."
                ));
            }

            var changed = false;
            if (!string.IsNullOrWhiteSpace(mExpression))
            {
                var partition = existingTable!.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>().FirstOrDefault(p => p.Source is MPartitionSource);
                if (partition?.Source is MPartitionSource mSource && !string.Equals(mSource.Expression, mExpression, StringComparison.Ordinal))
                {
                    mSource.Expression = mExpression;
                    changed = true;
                }
            }

            var description = ReadString(root, "description");
            if (description != null && !string.Equals(existingTable!.Description, description, StringComparison.Ordinal))
            {
                existingTable.Description = description;
                changed = true;
            }

            if (root.TryGetProperty("isHidden", out var hiddenElement) && hiddenElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                var hidden = hiddenElement.GetBoolean();
                if (existingTable!.IsHidden != hidden)
                {
                    existingTable.IsHidden = hidden;
                    changed = true;
                }
            }

            if (!changed)
            {
                return BuildResult(true, tableName, existingTable!, "no_change", validation, null);
            }

            await _modelOperations.SaveChangesAsync(cancellationToken);
            _stateCache.Invalidate();

            if (process)
            {
                var existingPartitionName = existingTable!.Partitions
                    .Cast<Microsoft.AnalysisServices.Tabular.Partition>()
                    .FirstOrDefault(p => p.Source is MPartitionSource)?.Name ?? tableName;
                var (materialized, warning) = await TryMaterializeAsync(tableName, existingPartitionName, cancellationToken);
                if (!materialized)
                {
                    var postRefreshSnapshot = _stateCache.GetSnapshot(forceRefresh: true);
                    var partialTable = postRefreshSnapshot.TablesByName.TryGetValue(tableName, out var pt) ? pt : existingTable;
                    return BuildResult(true, tableName, partialTable, "updated", validation, ErrorEnvelope(
                        "SchemaNotMaterialized",
                        warning!,
                        "Run model_refresh, or open Power Query in Power BI Desktop and Close & Apply."
                    ));
                }
            }

            var refreshed = _stateCache.GetSnapshot(forceRefresh: true).TablesByName[tableName];
            return BuildResult(true, tableName, refreshed, "updated", validation, null);
        }

        if (string.IsNullOrWhiteSpace(mExpression))
        {
            return BuildResult(false, tableName, null, "no_change", validation, ErrorEnvelope(
                "InvalidArgument",
                "mExpression is required for table creation.",
                "Provide mExpression when action is upsert and table does not exist."
            ));
        }

        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var newTable = new Table
        {
            Name = tableName,
            Description = ReadString(root, "description"),
            IsHidden = ReadBool(root, "isHidden", false)
        };
        newTable.Partitions.Add(new Microsoft.AnalysisServices.Tabular.Partition
        {
            Name = tableName,
            Source = new MPartitionSource { Expression = mExpression }
        });

        // CRITICAL for headless table creation: the AS engine never infers columns from an M partition
        // expression in TOM sessions -- that inference is done by Desktop's mashup engine at
        // "Close & Apply", which cannot be triggered programmatically. Without explicit DataColumns the
        // table stays at 0 columns forever regardless of refreshes (verified live; MCP_LIVE_MODEL_AUDIT.md,
        // finding H2). So define the columns up front: caller-provided specs win, otherwise infer them
        // from the M expression's schema-bearing constructs.
        var explicitColumns = ParseColumnSpecs(root);
        var columnSpecs = explicitColumns.Count > 0
            ? explicitColumns
            : MColumnSchemaInferencer.InferColumns(mExpression)
                .Select(c => (c.Name, c.DataType, SourceColumn: c.Name))
                .ToList();
        var columnSource = explicitColumns.Count > 0 ? "explicit"
            : columnSpecs.Count > 0 ? "inferred_from_m"
            : "none";

        foreach (var (colName, colType, sourceColumn) in columnSpecs)
        {
            newTable.Columns.Add(new DataColumn
            {
                Name = colName,
                DataType = colType,
                SourceColumn = sourceColumn
            });
        }

        if (columnSpecs.Count == 0)
        {
            validation.Warnings.Add(new ValidationFinding
            {
                Rule = "TBL-COLUMNS",
                Severity = "warning",
                Message = "No columns could be inferred from the M expression and none were provided. " +
                          "Without explicit columns the AS engine cannot materialize the table's schema in a headless session.",
                Suggestion = "Pass columns: [{ name, dataType, sourceColumn? }] matching the M output, or add a Table.TransformColumnTypes step to the M expression."
            });
        }

        model.Tables.Add(newTable);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        _stateCache.Invalidate();

        if (process)
        {
            var (materialized, warning) = await TryMaterializeAsync(tableName, tableName, cancellationToken);
            if (!materialized)
            {
                // Table schema (the TOM object itself) was committed successfully; only the M-expression
                // evaluation / column inference didn't complete within the poll window. Invalidate so the
                // next read sees the committed (but still-pending) table rather than a stale cache entry.
                _stateCache.Invalidate();
                var postRefreshSnapshot = _stateCache.GetSnapshot(forceRefresh: true);
                var partial = postRefreshSnapshot.TablesByName.TryGetValue(tableName, out var t) ? t : newTable;
                return BuildResult(true, tableName, partial, "created", validation, ErrorEnvelope(
                    "SchemaNotMaterialized",
                    warning!,
                    "Run model_refresh, or open Power Query in Power BI Desktop and Close & Apply."
                ));
            }
        }

        var created = _stateCache.GetSnapshot(forceRefresh: true).TablesByName[tableName];
        return BuildResult(true, tableName, created, "created", validation, null);
    }

    private async Task<object> HandleDeleteAsync(string tableName, CancellationToken cancellationToken)
    {
        var snapshot = _stateCache.GetSnapshot(forceRefresh: true);
        if (!snapshot.TablesByName.TryGetValue(tableName, out var table))
        {
            return Error("TableNotFound", $"Table '{tableName}' does not exist.", "Use pbi_read scope:'tables' to inspect current tables.");
        }

        try
        {
            var model = _modelOperations.GetModel();
            model.Tables.Remove(table);
            await _modelOperations.SaveChangesAsync(cancellationToken);
            _stateCache.Invalidate();
            return BuildResult(true, tableName, null, "deleted", new AbisWriteRulesValidationResult(), null);
        }
        catch (OperationException ex)
        {
            return BuildResult(false, tableName, table, "no_change", new AbisWriteRulesValidationResult(), ErrorEnvelope(
                "ManualActionRequired",
                ex.Message,
                "Delete the table directly in Power BI Desktop Model view, then rerun pbi_read."
            ));
        }
    }

    private async Task<object> HandleRenameAsync(string tableName, JsonElement root, CancellationToken cancellationToken)
    {
        var newName = ReadString(root, "newName");
        if (string.IsNullOrWhiteSpace(newName))
        {
            return Error("InvalidArgument", "newName is required for rename action.", "Set parameter 'newName'.");
        }

        var snapshot = _stateCache.GetSnapshot(forceRefresh: true);
        if (!snapshot.TablesByName.TryGetValue(tableName, out var table))
        {
            return Error("TableNotFound", $"Table '{tableName}' does not exist.", "Use pbi_read scope:'tables' to inspect current tables.");
        }

        if (snapshot.TablesByName.ContainsKey(newName))
        {
            return Error("NameConflict", $"Target table '{newName}' already exists.", "Choose a different newName.");
        }

        table.RequestRename(newName);
        await _modelOperations.SaveChangesAsync(cancellationToken);
        _stateCache.Invalidate();
        var renamed = _stateCache.GetSnapshot(forceRefresh: true).TablesByName[newName];
        var validation = new AbisWriteRulesValidationResult();
        validation.Warnings.Add(new ValidationFinding
        {
            Rule = "RENAME_NOTE",
            Severity = "warning",
            Message = "Table rename completed. TOM measure references remain valid.",
            Suggestion = "Refresh dependent scripts and metadata caches."
        });
        return BuildResult(true, newName, renamed, "renamed", validation, null);
    }

    /// <summary>
    /// Refreshes the given partition and polls for schema materialization, instead of a single
    /// fire-and-forget RequestRefresh()+SaveChanges(). Power BI Desktop's local AS engine does not
    /// guarantee immediate schema materialization for M-sourced tables in headless/automated sessions --
    /// column inference is triggered by query evaluation, not by the refresh command alone. This mirrors
    /// the approach already proven out in the (unregistered) legacy update_powerquery_expression capability
    /// via PowerQuerySchemaMaterializationWaiter, which this tool previously did not use at all.
    /// </summary>
    private async Task<(bool Materialized, string? Warning)> TryMaterializeAsync(
        string tableName,
        string partitionName,
        CancellationToken cancellationToken)
    {
        try
        {
            if (_partitionService != null)
            {
                var refreshResult = await _partitionService.RefreshPartitionAsync(tableName, partitionName, cancellationToken);
                if (!refreshResult.Success)
                {
                    return (false, $"Partition refresh failed for table '{tableName}': {refreshResult.Message}");
                }
            }
            else
            {
                _modelOperations.EnsureConnected();
                var model = _modelOperations.GetModel();
                var partition = model.Tables[tableName]?.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>()
                    .FirstOrDefault(p => string.Equals(p.Name, partitionName, StringComparison.OrdinalIgnoreCase));
                partition?.RequestRefresh(Microsoft.AnalysisServices.Tabular.RefreshType.Full);
                await _modelOperations.SaveChangesAsync(cancellationToken);
            }

            _stateCache.Invalidate();
            var materialized = await _schemaWaiter.WaitForSchemaAsync(tableName, maxAttempts: 10, delayMs: 500, cancellationToken);
            _stateCache.Invalidate();

            if (!materialized)
            {
                var diagnostics = await _schemaWaiter.GetDiagnosticsAsync(tableName, cancellationToken);
                return (false,
                    $"Table '{tableName}' schema did not materialize after refresh (known Power BI Desktop " +
                    $"limitation for M-sourced tables in automated sessions: column inference can lag the " +
                    $"refresh command). {diagnostics.Message}");
            }

            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, $"Refresh failed for table '{tableName}': {ex.Message}");
        }
    }

    /// <summary>
    /// Reads the optional "columns" argument: an array of { name, dataType, sourceColumn? } objects.
    /// dataType accepts TOM enum names (Int64, Double, Decimal, String, DateTime, Boolean, Binary) and,
    /// as a convenience, M type names (Int64.Type, type text, ...). Tolerates the value arriving as a
    /// JSON-encoded string (same MCP client quirk as pbi_write_measure's "measures"; finding C1).
    /// </summary>
    private static List<(string Name, Microsoft.AnalysisServices.Tabular.DataType DataType, string SourceColumn)> ParseColumnSpecs(JsonElement root)
    {
        var specs = new List<(string, Microsoft.AnalysisServices.Tabular.DataType, string)>();
        if (!root.TryGetProperty("columns", out var columnsNode))
        {
            return specs;
        }

        if (columnsNode.ValueKind == JsonValueKind.String)
        {
            var raw = columnsNode.GetString();
            if (string.IsNullOrWhiteSpace(raw))
                return specs;
            try
            {
                using var doc = JsonDocument.Parse(raw);
                columnsNode = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return specs;
            }
        }

        if (columnsNode.ValueKind != JsonValueKind.Array)
        {
            return specs;
        }

        foreach (var item in columnsNode.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                continue;
            var name = ReadString(item, "name");
            if (string.IsNullOrWhiteSpace(name))
                continue;
            var typeText = ReadString(item, "dataType") ?? "String";
            var dataType = Enum.TryParse<Microsoft.AnalysisServices.Tabular.DataType>(typeText, ignoreCase: true, out var parsed)
                ? parsed
                : MColumnSchemaInferencer.MapMType(typeText);
            var sourceColumn = ReadString(item, "sourceColumn") ?? name;
            specs.Add((name, dataType, sourceColumn));
        }

        return specs;
    }

    private AbisWriteRulesValidationResult ValidateM(string tableName, JsonElement root, string? mExpression, ModelStateSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(mExpression))
        {
            return new AbisWriteRulesValidationResult();
        }

        var allowFactDimRefs = false;
        if (root.TryGetProperty("validation", out var validationElement) && validationElement.ValueKind == JsonValueKind.Object)
        {
            allowFactDimRefs = ReadBool(validationElement, "allowFactDimRefs", false);
        }

        var rawColumns = snapshot.TablesByName.Keys
            .Where(name => name.StartsWith("raw_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(
                name => name,
                name => (IReadOnlyCollection<string>)snapshot.TablesByName[name].Columns.Cast<Column>().Select(c => c.Name).ToList(),
                StringComparer.OrdinalIgnoreCase);

        return _validator.ValidateM(mExpression, new MValidationContext
        {
            TableName = tableName,
            AllowFactDimRefs = allowFactDimRefs,
            ModelTableNames = new HashSet<string>(snapshot.TablesByName.Keys, StringComparer.OrdinalIgnoreCase),
            SourceColumnsByRawTable = rawColumns
        });
    }

    private static bool HasMaterializedSchema(Table table)
    {
        return table.Columns.Cast<Column>()
            .Any(c => !c.Name.StartsWith("RowNumber", StringComparison.OrdinalIgnoreCase));
    }

    private static object BuildResult(
        bool success,
        string tableName,
        Table? table,
        string action,
        AbisWriteRulesValidationResult validation,
        object? error)
    {
        var userColumnCount = table == null
            ? 0
            : table.Columns.Cast<Column>().Count(c => !c.Name.StartsWith("RowNumber", StringComparison.OrdinalIgnoreCase));
        return new
        {
            success,
            table = tableName,
            tomId = table != null ? TryGetTomId(table) : null,
            action,
            schemaMaterialized = table != null && HasMaterializedSchema(table),
            columnCount = userColumnCount,
            validationWarnings = validation.Warnings,
            validationErrors = validation.Errors,
            error
        };
    }

    private static object ErrorEnvelope(string code, string message, string nextStep)
        => new { code, message, nextStep };

    private static object Error(string code, string message, string nextStep)
        => new
        {
            success = false,
            error = ErrorEnvelope(code, message, nextStep)
        };

    private static string? ReadString(JsonElement obj, string prop)
    {
        if (obj.TryGetProperty(prop, out var value) && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }
        return null;
    }

    private static bool ReadBool(JsonElement obj, string prop, bool defaultValue)
    {
        if (obj.TryGetProperty(prop, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return value.GetBoolean();
        }
        return defaultValue;
    }

    private static int? TryGetTomId(MetadataObject obj)
    {
        var id = obj.GetType().GetProperty("ID")?.GetValue(obj) ?? obj.GetType().GetProperty("ObjectID")?.GetValue(obj);
        if (id is int intId)
        {
            return intId;
        }

        if (int.TryParse(id?.ToString(), out var parsed))
        {
            return parsed;
        }

        return null;
    }
}
