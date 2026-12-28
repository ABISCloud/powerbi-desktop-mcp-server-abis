using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Validation;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.V2;

public sealed class PbiWriteMeasure : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly DaxExpressionValidator _daxValidator;
    private readonly ModelStateCache _stateCache;
    private readonly FileLogger? _logger;

    public PbiWriteMeasure(
        IModelOperations modelOperations,
        DaxExpressionValidator daxValidator,
        ModelStateCache stateCache,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _daxValidator = daxValidator;
        _stateCache = stateCache;
        _logger = logger;
    }

    public string Name => "pbi.writeMeasure";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || parameters.Value.ValueKind != JsonValueKind.Object)
        {
            return ErrorResult("InvalidArgument", "Request body is required.", "Provide measures payload.");
        }

        var root = parameters.Value;
        var items = ParseMeasureItems(root).ToList();
        if (items.Count == 0)
        {
            return ErrorResult("InvalidArgument", "No measure items provided.", "Provide measures object or measures array.");
        }

        var mode = (ReadString(root, "mode") ?? "upsert").ToLowerInvariant();
        if (mode is not ("upsert" or "create_only" or "update_only"))
        {
            return ErrorResult("InvalidArgument", $"Unsupported mode '{mode}'.", "Use upsert, create_only, or update_only.");
        }

        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var compatibilityLevel = model.Database?.CompatibilityLevel ?? 0;
        if (compatibilityLevel < 1567 && ReadBoolEnv("BLOCK_LEGACY_WRITES"))
        {
            return ErrorResult(
                "CompatibilityBlocked",
                $"Compatibility level {compatibilityLevel} is below required 1567.",
                "Upgrade compatibility level in Power BI Desktop and reconnect."
            );
        }

        var snapshot = _stateCache.GetSnapshot(forceRefresh: true);
        var knownTables = new HashSet<string>(snapshot.TablesByName.Keys, StringComparer.OrdinalIgnoreCase);
        var knownMeasures = new HashSet<string>(snapshot.MeasuresByKey.Keys.Select(k => k.Name), StringComparer.OrdinalIgnoreCase);
        var knownColumns = new HashSet<string>(
            snapshot.TablesByName.Values.SelectMany(t => t.Columns.Cast<Column>()).Select(c => c.Name),
            StringComparer.OrdinalIgnoreCase);

        var validationRoot = root.TryGetProperty("validation", out var validationNode) && validationNode.ValueKind == JsonValueKind.Object
            ? validationNode
            : default;

        var requireDescriptionMinLen = validationRoot.ValueKind == JsonValueKind.Object ? ReadInt(validationRoot, "requireDescriptionMinLen", 0) : 0;
        var requireFormatString = validationRoot.ValueKind == JsonValueKind.Object && ReadBool(validationRoot, "requireFormatString", false);
        var requireDisplayFolder = validationRoot.ValueKind == JsonValueKind.Object && ReadBool(validationRoot, "requireDisplayFolder", false);

        var results = new List<object>();
        var created = 0;
        var updated = 0;
        var skipped = 0;
        var failed = 0;

        foreach (var item in items)
        {
            var itemWarnings = new List<ValidationFinding>();
            var itemErrors = new List<ValidationFinding>();

            if (string.IsNullOrWhiteSpace(item.Table) || string.IsNullOrWhiteSpace(item.Name))
            {
                itemErrors.Add(new ValidationFinding
                {
                    Rule = "MEAS-INPUT",
                    Severity = "error",
                    Message = "table and name are required for each measure item."
                });
                failed++;
                results.Add(ToItemResult(item, "failed", itemWarnings, itemErrors, "InvalidArgument", "Missing table/name.", "Provide table and name."));
                continue;
            }

            if (!knownTables.Contains(item.Table))
            {
                itemErrors.Add(new ValidationFinding
                {
                    Rule = "MEAS-TABLE",
                    Severity = "error",
                    Message = $"Table '{item.Table}' does not exist."
                });
                failed++;
                results.Add(ToItemResult(item, "failed", itemWarnings, itemErrors, "TableNotFound", $"Table '{item.Table}' does not exist.", "Use pbi_read scope:'tables' then retry."));
                continue;
            }

            var refValidation = _daxValidator.ValidateReferences(item.Expression ?? string.Empty, knownTables, knownMeasures, knownColumns);
            foreach (var err in refValidation.Errors)
            {
                itemErrors.Add(new ValidationFinding
                {
                    Rule = "DAX-REF",
                    Severity = "error",
                    Message = err
                });
            }

            if (requireDescriptionMinLen > 0 && (item.Description?.Length ?? 0) < requireDescriptionMinLen)
            {
                itemErrors.Add(new ValidationFinding
                {
                    Rule = "MEAS_002",
                    Severity = "error",
                    Message = $"Description length must be >= {requireDescriptionMinLen}."
                });
            }

            if (requireFormatString && string.IsNullOrWhiteSpace(item.FormatString))
            {
                itemErrors.Add(new ValidationFinding
                {
                    Rule = "MEAS_001",
                    Severity = "error",
                    Message = "FormatString is required."
                });
            }

            if (requireDisplayFolder && string.IsNullOrWhiteSpace(item.DisplayFolder))
            {
                itemErrors.Add(new ValidationFinding
                {
                    Rule = "MEAS_003",
                    Severity = "error",
                    Message = "DisplayFolder is required."
                });
            }

            if (itemErrors.Count > 0)
            {
                failed++;
                results.Add(ToItemResult(item, "failed", itemWarnings, itemErrors, "ValidationFailed", "Validation failed.", "Fix validationErrors and retry."));
                continue;
            }

            var table = snapshot.TablesByName[item.Table];
            var key = (item.Table, item.Name);
            var exists = snapshot.MeasuresByKey.TryGetValue(key, out var existingMeasure);
            if (mode == "create_only" && exists)
            {
                skipped++;
                results.Add(ToItemResult(item, "skipped", itemWarnings, itemErrors, null, null, null));
                continue;
            }

            if (mode == "update_only" && !exists)
            {
                skipped++;
                results.Add(ToItemResult(item, "skipped", itemWarnings, itemErrors, null, null, null));
                continue;
            }

            try
            {
                if (!exists)
                {
                    var newMeasure = new Measure
                    {
                        Name = item.Name,
                        Expression = item.Expression ?? string.Empty,
                        FormatString = item.FormatString,
                        DisplayFolder = item.DisplayFolder,
                        Description = item.Description,
                        IsHidden = item.IsHidden ?? false
                    };
                    table.Measures.Add(newMeasure);
                    await _modelOperations.SaveChangesAsync(cancellationToken);
                    created++;
                    knownMeasures.Add(item.Name);
                }
                else
                {
                    var changed = false;
                    if (!string.Equals(existingMeasure!.Expression, item.Expression, StringComparison.Ordinal))
                    {
                        existingMeasure.Expression = item.Expression ?? string.Empty;
                        changed = true;
                    }
                    if (item.FormatString != null && !string.Equals(existingMeasure.FormatString, item.FormatString, StringComparison.Ordinal))
                    {
                        existingMeasure.FormatString = item.FormatString;
                        changed = true;
                    }
                    if (item.DisplayFolder != null && !string.Equals(existingMeasure.DisplayFolder, item.DisplayFolder, StringComparison.Ordinal))
                    {
                        existingMeasure.DisplayFolder = item.DisplayFolder;
                        changed = true;
                    }
                    if (item.Description != null && !string.Equals(existingMeasure.Description, item.Description, StringComparison.Ordinal))
                    {
                        existingMeasure.Description = item.Description;
                        changed = true;
                    }
                    if (item.IsHidden.HasValue && existingMeasure.IsHidden != item.IsHidden.Value)
                    {
                        existingMeasure.IsHidden = item.IsHidden.Value;
                        changed = true;
                    }

                    if (!changed)
                    {
                        skipped++;
                        results.Add(ToItemResult(item, "skipped", itemWarnings, itemErrors, null, null, null));
                        continue;
                    }

                    await _modelOperations.SaveChangesAsync(cancellationToken);
                    updated++;
                }

                _stateCache.Invalidate();
                snapshot = _stateCache.GetSnapshot(forceRefresh: true);
                results.Add(ToItemResult(item, exists ? "updated" : "created", itemWarnings, itemErrors, null, null, null));
            }
            catch (Exception ex)
            {
                failed++;
                results.Add(ToItemResult(item, "failed", itemWarnings, itemErrors, "TomError", ex.Message, "Review error and retry the failed measure item."));
            }
        }

        if (_logger != null)
        {
            await _logger.LogInfoAsync($"pbi_write_measure completed. total={items.Count} created={created} updated={updated} skipped={skipped} failed={failed}", cancellationToken);
        }

        return new
        {
            success = failed == 0,
            total = items.Count,
            created,
            updated,
            skipped,
            failed,
            results
        };
    }

    private static IEnumerable<MeasureItem> ParseMeasureItems(JsonElement root)
    {
        if (!root.TryGetProperty("measures", out var measuresNode))
        {
            yield break;
        }

        // Defensive fallback: some MCP clients stringify an object/array-typed argument into JSON text
        // when the declared schema doesn't clearly commit to a single type (this was observed live —
        // "measures" arrived as a JSON-encoded string instead of a native array even after the schema was
        // changed to `anyOf: [array, object]`; see MCP_LIVE_MODEL_AUDIT.md, finding C1). Re-parse it here
        // rather than relying on every client to serialize it correctly.
        if (measuresNode.ValueKind == JsonValueKind.String)
        {
            var raw = measuresNode.GetString();
            if (!string.IsNullOrWhiteSpace(raw))
            {
                JsonElement parsed;
                try
                {
                    using var doc = JsonDocument.Parse(raw);
                    parsed = doc.RootElement.Clone();
                }
                catch (JsonException)
                {
                    yield break;
                }
                measuresNode = parsed;
            }
        }

        if (measuresNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in measuresNode.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object)
                {
                    yield return ParseMeasureItem(item);
                }
            }
            yield break;
        }

        if (measuresNode.ValueKind == JsonValueKind.Object)
        {
            yield return ParseMeasureItem(measuresNode);
        }
    }

    private static MeasureItem ParseMeasureItem(JsonElement item) => new()
    {
        Table = ReadString(item, "table") ?? string.Empty,
        Name = ReadString(item, "name") ?? string.Empty,
        Expression = ReadString(item, "expression"),
        FormatString = ReadString(item, "formatString"),
        DisplayFolder = ReadString(item, "displayFolder"),
        Description = ReadString(item, "description"),
        IsHidden = item.TryGetProperty("isHidden", out var hidden) && hidden.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? hidden.GetBoolean()
            : null
    };

    private static object ToItemResult(
        MeasureItem item,
        string outcome,
        List<ValidationFinding> warnings,
        List<ValidationFinding> errors,
        string? errorCode,
        string? errorMessage,
        string? nextStep)
        => new
        {
            table = item.Table,
            name = item.Name,
            outcome,
            validationWarnings = warnings,
            validationErrors = errors,
            error = errorCode == null ? null : new
            {
                code = errorCode,
                message = errorMessage,
                nextStep
            }
        };

    private static object ErrorResult(string code, string message, string nextStep)
        => new
        {
            success = false,
            error = new
            {
                code,
                message,
                nextStep
            }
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

    private static int ReadInt(JsonElement obj, string prop, int defaultValue)
    {
        if (obj.TryGetProperty(prop, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed))
        {
            return parsed;
        }
        return defaultValue;
    }

    private static bool ReadBoolEnv(string key)
    {
        var value = Environment.GetEnvironmentVariable(key);
        return string.Equals(value, "1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class MeasureItem
    {
        public string Table { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string? Expression { get; init; }
        public string? FormatString { get; init; }
        public string? DisplayFolder { get; init; }
        public string? Description { get; init; }
        public bool? IsHidden { get; init; }
    }
}
