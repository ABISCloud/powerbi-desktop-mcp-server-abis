using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Services.V2;

public sealed class ModelStateSnapshot
{
    public DateTime CapturedAtUtc { get; init; }
    public IReadOnlyDictionary<string, Table> TablesByName { get; init; } = new Dictionary<string, Table>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<(string Table, string Name), Measure> MeasuresByKey { get; init; } =
        new Dictionary<(string Table, string Name), Measure>();
    public IReadOnlyDictionary<(string FromTable, string FromColumn, string ToTable, string ToColumn), SingleColumnRelationship> RelationshipsByTuple { get; init; } =
        new Dictionary<(string FromTable, string FromColumn, string ToTable, string ToColumn), SingleColumnRelationship>();
}

public sealed class ModelStateCache
{
    private readonly IModelOperations _modelOperations;
    private readonly object _lock = new();
    private ModelStateSnapshot? _cached;

    public ModelStateCache(IModelOperations modelOperations)
    {
        _modelOperations = modelOperations;
    }

    public void Invalidate()
    {
        lock (_lock)
        {
            _cached = null;
        }
    }

    public ModelStateSnapshot GetSnapshot(bool forceRefresh = false)
    {
        lock (_lock)
        {
            if (!forceRefresh && _cached != null)
            {
                return _cached;
            }

            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();

            var tables = model.Tables.Cast<Table>()
                .ToDictionary(t => t.Name, t => t, StringComparer.OrdinalIgnoreCase);

            var measures = new Dictionary<(string Table, string Name), Measure>();
            foreach (var table in tables.Values)
            {
                foreach (var measure in table.Measures.Cast<Measure>())
                {
                    measures[(table.Name, measure.Name)] = measure;
                }
            }

            var relationships = model.Relationships.Cast<SingleColumnRelationship>()
                .Where(r => r.FromTable != null && r.FromColumn != null && r.ToTable != null && r.ToColumn != null)
                .ToDictionary(
                    r => (r.FromTable!.Name, r.FromColumn!.Name, r.ToTable!.Name, r.ToColumn!.Name),
                    r => r);

            _cached = new ModelStateSnapshot
            {
                CapturedAtUtc = DateTime.UtcNow,
                TablesByName = tables,
                MeasuresByKey = measures,
                RelationshipsByTuple = relationships
            };

            return _cached;
        }
    }
}
