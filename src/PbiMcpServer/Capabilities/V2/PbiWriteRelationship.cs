using System.Reflection;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.V2;

public sealed class PbiWriteRelationship : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly ModelStateCache _stateCache;
    private readonly FileLogger? _logger;

    public PbiWriteRelationship(IModelOperations modelOperations, ModelStateCache stateCache, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _stateCache = stateCache;
        _logger = logger;
    }

    public string Name => "pbi.writeRelationship";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (parameters == null || parameters.Value.ValueKind != JsonValueKind.Object)
        {
            return ErrorResult("InvalidArgument", "Request body is required.", "Provide relationships payload.");
        }

        var root = parameters.Value;
        var mode = (ReadString(root, "mode") ?? "upsert").ToLowerInvariant();
        if (mode is not ("upsert" or "create_only"))
        {
            return ErrorResult("InvalidArgument", $"Unsupported mode '{mode}'.", "Use upsert or create_only.");
        }

        var items = ParseItems(root).ToList();
        if (items.Count == 0)
        {
            return ErrorResult("InvalidArgument", "No relationship items provided.", "Provide relationships object or array.");
        }

        var created = 0;
        var updated = 0;
        var skipped = 0;
        var failed = 0;
        var results = new List<object>();

        var snapshot = _stateCache.GetSnapshot(forceRefresh: true);
        foreach (var item in items)
        {
            if (string.Equals(item.Cardinality, "ManyToMany", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(item.CrossFilterDirection, "Both", StringComparison.OrdinalIgnoreCase))
            {
                failed++;
                results.Add(ItemError(item, "InvalidArgument", "ManyToMany requires crossFilterDirection='Both'.", "Set crossFilterDirection to 'Both' and retry."));
                continue;
            }

            if (!snapshot.TablesByName.TryGetValue(item.FromTable, out var fromTable))
            {
                failed++;
                results.Add(ItemError(item, "TableNotFound", $"fromTable '{item.FromTable}' not found.", "Use pbi_read scope:'tables' and retry."));
                continue;
            }

            if (!snapshot.TablesByName.TryGetValue(item.ToTable, out var toTable))
            {
                failed++;
                results.Add(ItemError(item, "TableNotFound", $"toTable '{item.ToTable}' not found.", "Use pbi_read scope:'tables' and retry."));
                continue;
            }

            var fromColumn = fromTable.Columns.Cast<Column>().FirstOrDefault(c => c.Name.Equals(item.FromColumn, StringComparison.OrdinalIgnoreCase));
            if (fromColumn == null)
            {
                failed++;
                results.Add(ItemError(item, "ColumnNotFound", $"Column '{item.FromColumn}' not found in table '{item.FromTable}'.", "Use pbi_read scope:'columns' for current column names."));
                continue;
            }

            var toColumn = toTable.Columns.Cast<Column>().FirstOrDefault(c => c.Name.Equals(item.ToColumn, StringComparison.OrdinalIgnoreCase));
            if (toColumn == null)
            {
                failed++;
                results.Add(ItemError(item, "ColumnNotFound", $"Column '{item.ToColumn}' not found in table '{item.ToTable}'.", "Use pbi_read scope:'columns' for current column names."));
                continue;
            }

            var tuple = (item.FromTable, item.FromColumn, item.ToTable, item.ToColumn);
            var exists = snapshot.RelationshipsByTuple.TryGetValue(tuple, out var existingRel);
            if (mode == "create_only" && exists)
            {
                skipped++;
                results.Add(ItemOutcome(item, "skipped", null));
                continue;
            }

            try
            {
                if (!exists)
                {
                    var relationship = new SingleColumnRelationship
                    {
                        FromColumn = fromColumn,
                        ToColumn = toColumn,
                        IsActive = item.IsActive ?? true
                    };
                    ApplyRelationshipProperties(relationship, item.Cardinality, item.CrossFilterDirection);
                    _modelOperations.GetModel().Relationships.Add(relationship);
                    await _modelOperations.SaveChangesAsync(cancellationToken);
                    created++;
                }
                else
                {
                    var changed = false;
                    if (item.IsActive.HasValue && existingRel!.IsActive != item.IsActive.Value)
                    {
                        existingRel.IsActive = item.IsActive.Value;
                        changed = true;
                    }

                    changed |= ApplyRelationshipProperties(existingRel!, item.Cardinality, item.CrossFilterDirection);
                    if (!changed)
                    {
                        skipped++;
                        results.Add(ItemOutcome(item, "skipped", null));
                        continue;
                    }

                    await _modelOperations.SaveChangesAsync(cancellationToken);
                    updated++;
                }

                _stateCache.Invalidate();
                snapshot = _stateCache.GetSnapshot(forceRefresh: true);
                results.Add(ItemOutcome(item, exists ? "updated" : "created", null));
            }
            catch (Exception ex)
            {
                failed++;
                results.Add(ItemOutcome(item, "failed", new
                {
                    code = "TomError",
                    message = ex.Message,
                    nextStep = "Review the relationship definition and retry."
                }));
            }
        }

        if (_logger != null)
        {
            await _logger.LogInfoAsync($"pbi_write_relationship completed. total={items.Count} created={created} updated={updated} skipped={skipped} failed={failed}", cancellationToken);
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

    // NOTE: an earlier version set properties named "Cardinality"/"CrossFilterDirection" via
    // reflection — those properties do not exist on TOM's SingleColumnRelationship (the real ones
    // are FromCardinality/ToCardinality and CrossFilteringBehavior), so both settings were silently
    // ignored on create and update. RelationshipPropertyMapper owns the correct mapping now.
    private static bool ApplyRelationshipProperties(SingleColumnRelationship relationship, string? cardinality, string? crossFilterDirection)
    {
        var changed = false;
        if (!string.IsNullOrWhiteSpace(cardinality))
        {
            changed |= RelationshipPropertyMapper.ApplyCardinality(relationship, cardinality);
        }

        if (!string.IsNullOrWhiteSpace(crossFilterDirection))
        {
            changed |= RelationshipPropertyMapper.ApplyCrossFilterDirection(relationship, crossFilterDirection);
        }

        return changed;
    }

    private static IEnumerable<RelationshipItem> ParseItems(JsonElement root)
    {
        if (!root.TryGetProperty("relationships", out var relationshipsNode))
        {
            yield break;
        }

        // Defensive fallback: some MCP clients stringify an object/array-typed argument into JSON text
        // when the declared schema doesn't clearly commit to a single type (observed live for the
        // equivalent "measures" argument on pbi_write_measure; see MCP_LIVE_MODEL_AUDIT.md, finding C2).
        if (relationshipsNode.ValueKind == JsonValueKind.String)
        {
            var raw = relationshipsNode.GetString();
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
                relationshipsNode = parsed;
            }
        }

        if (relationshipsNode.ValueKind == JsonValueKind.Array)
        {
            foreach (var rel in relationshipsNode.EnumerateArray())
            {
                if (rel.ValueKind == JsonValueKind.Object)
                {
                    yield return ParseItem(rel);
                }
            }
            yield break;
        }

        if (relationshipsNode.ValueKind == JsonValueKind.Object)
        {
            yield return ParseItem(relationshipsNode);
        }
    }

    private static RelationshipItem ParseItem(JsonElement node) => new()
    {
        FromTable = ReadString(node, "fromTable") ?? string.Empty,
        FromColumn = ReadString(node, "fromColumn") ?? string.Empty,
        ToTable = ReadString(node, "toTable") ?? string.Empty,
        ToColumn = ReadString(node, "toColumn") ?? string.Empty,
        Cardinality = ReadString(node, "cardinality") ?? "ManyToOne",
        CrossFilterDirection = ReadString(node, "crossFilterDirection") ?? "Single",
        IsActive = node.TryGetProperty("isActive", out var activeNode) && activeNode.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? activeNode.GetBoolean()
            : true
    };

    private static object ItemError(RelationshipItem item, string code, string message, string nextStep)
        => ItemOutcome(item, "failed", new { code, message, nextStep });

    private static object ItemOutcome(RelationshipItem item, string outcome, object? error)
        => new
        {
            fromTable = item.FromTable,
            fromColumn = item.FromColumn,
            toTable = item.ToTable,
            toColumn = item.ToColumn,
            outcome,
            error
        };

    private static object ErrorResult(string code, string message, string nextStep)
        => new
        {
            success = false,
            error = new { code, message, nextStep }
        };

    private static string? ReadString(JsonElement obj, string prop)
    {
        if (obj.TryGetProperty(prop, out var value) && value.ValueKind == JsonValueKind.String)
        {
            return value.GetString();
        }
        return null;
    }

    private sealed class RelationshipItem
    {
        public string FromTable { get; init; } = string.Empty;
        public string FromColumn { get; init; } = string.Empty;
        public string ToTable { get; init; } = string.Empty;
        public string ToColumn { get; init; } = string.Empty;
        public string Cardinality { get; init; } = "ManyToOne";
        public string CrossFilterDirection { get; init; } = "Single";
        public bool? IsActive { get; init; } = true;
    }
}
