using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.V2;

namespace PbiMcpServer.Services.Reporting.Write;

public sealed class FieldResolutionResult
{
    public FieldRef? Resolved { get; init; }
    public string? Error { get; init; }
    public bool Success => Resolved != null;
}

/// <summary>
/// Resolves a caller-supplied {table, name, kind?} reference against the live TOM model,
/// reusing ModelStateCache exactly as PbiWriteTable does -- no separate model-access path.
/// </summary>
public sealed class FieldReferenceResolver
{
    private readonly ModelStateCache _stateCache;

    public FieldReferenceResolver(ModelStateCache stateCache)
    {
        _stateCache = stateCache;
    }

    public FieldResolutionResult Resolve(string table, string name, string? kindHint)
    {
        var snapshot = _stateCache.GetSnapshot(forceRefresh: true);

        if (!snapshot.TablesByName.TryGetValue(table, out var tomTable))
        {
            return new FieldResolutionResult { Error = $"Table '{table}' not found in live model." };
        }

        var wantsMeasure = kindHint == null || string.Equals(kindHint, "measure", StringComparison.OrdinalIgnoreCase);
        var wantsColumn = kindHint == null || string.Equals(kindHint, "column", StringComparison.OrdinalIgnoreCase);

        if (wantsMeasure && snapshot.MeasuresByKey.ContainsKey((table, name)))
        {
            return new FieldResolutionResult
            {
                Resolved = new FieldRef { Table = table, Name = name, Kind = FieldKind.Measure }
            };
        }

        if (wantsColumn)
        {
            var column = tomTable.Columns.Cast<Column>()
                .FirstOrDefault(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            if (column != null)
            {
                return new FieldResolutionResult
                {
                    Resolved = new FieldRef { Table = table, Name = name, Kind = FieldKind.Column }
                };
            }
        }

        var kindDescription = kindHint == null ? "measure or column" : kindHint;
        return new FieldResolutionResult { Error = $"Field '{table}.{name}' not found as {kindDescription} in live model." };
    }
}
