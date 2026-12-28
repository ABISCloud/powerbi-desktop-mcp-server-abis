using System.Text.Json;

namespace PbiMcpServer.Services.Graph;

public sealed class GraphInferenceService
{
    private readonly JsonTreeWalker _walker;
    private readonly HintEngine _hintEngine;

    public GraphInferenceService(JsonTreeWalker walker, HintEngine hintEngine)
    {
        _walker = walker;
        _hintEngine = hintEngine;
    }

    public GraphResult Infer(JsonElement root, string rootIdentity, HintFile? hints = null)
    {
        var (nodesById, containmentEdges, rootId) = _walker.Build(root, rootIdentity, hints);

        var mutableNodes = nodesById.ToDictionary(k => k.Key, v => v.Value, StringComparer.Ordinal);
        var crossRefEdges = Array.Empty<GraphEdge>();
        var unresolvedRefs = 0;
        var canonicalAssigned = 0;
        var schemaName = hints?.SchemaName ?? "generic-json-v1";

        if (hints is not null)
        {
            var hintResult = _hintEngine.Apply(root, mutableNodes, containmentEdges, hints);
            crossRefEdges = hintResult.CrossReferenceEdges.ToArray();
            unresolvedRefs = hintResult.UnresolvedRefs;
            canonicalAssigned = hintResult.CanonicalIdsAssigned;
        }

        var allEdges = containmentEdges
            .Concat(crossRefEdges)
            .OrderBy(e => e.FromLineageId, StringComparer.Ordinal)
            .ThenBy(e => e.ToLineageId, StringComparer.Ordinal)
            .ThenBy(e => e.Relationship, StringComparer.Ordinal)
            .ThenBy(e => e.Via, StringComparer.Ordinal)
            .ToArray();

        var nodes = mutableNodes.Values
            .Select(ToGraphNode)
            .OrderBy(n => n.LineageId, StringComparer.Ordinal)
            .ToArray();

        var stats = new GraphStats(
            NodeCount: nodes.Length,
            EdgeCount: allEdges.Length,
            ContainmentEdges: containmentEdges.Count,
            CrossrefEdges: crossRefEdges.Length,
            UnresolvedRefs: unresolvedRefs,
            CanonicalIdsAssigned: canonicalAssigned);

        return new GraphResult(schemaName, rootId, nodes, allEdges, stats);
    }

    public GraphResult QueryLineage(GraphResult source, string lineageId, int depth, string direction)
    {
        if (depth < 0)
            throw new InvalidOperationException("depth must be greater than or equal to 0.");

        var nodesById = source.Nodes.ToDictionary(n => n.LineageId, StringComparer.Ordinal);
        if (!nodesById.ContainsKey(lineageId))
            throw new InvalidOperationException($"lineageId '{lineageId}' does not exist in the graph.");

        var outgoing = source.Edges
            .GroupBy(e => e.FromLineageId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var incoming = source.Edges
            .GroupBy(e => e.ToLineageId, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

        var visited = new HashSet<string>(StringComparer.Ordinal) { lineageId };
        var queue = new Queue<(string id, int level)>();
        queue.Enqueue((lineageId, 0));

        while (queue.Count > 0)
        {
            var (current, level) = queue.Dequeue();
            if (level >= depth)
                continue;

            IEnumerable<GraphEdge> neighbors = direction switch
            {
                "upstream" => incoming.GetValueOrDefault(current, new List<GraphEdge>()),
                "downstream" => outgoing.GetValueOrDefault(current, new List<GraphEdge>()),
                _ => outgoing.GetValueOrDefault(current, new List<GraphEdge>()).Concat(incoming.GetValueOrDefault(current, new List<GraphEdge>()))
            };

            foreach (var edge in neighbors)
            {
                var nextId = edge.FromLineageId == current ? edge.ToLineageId : edge.FromLineageId;
                if (visited.Add(nextId))
                    queue.Enqueue((nextId, level + 1));
            }
        }

        var slicedNodes = source.Nodes
            .Where(n => visited.Contains(n.LineageId))
            .OrderBy(n => n.LineageId, StringComparer.Ordinal)
            .ToArray();
        var slicedEdges = source.Edges
            .Where(e => visited.Contains(e.FromLineageId) && visited.Contains(e.ToLineageId))
            .OrderBy(e => e.FromLineageId, StringComparer.Ordinal)
            .ThenBy(e => e.ToLineageId, StringComparer.Ordinal)
            .ThenBy(e => e.Relationship, StringComparer.Ordinal)
            .ThenBy(e => e.Via, StringComparer.Ordinal)
            .ToArray();

        var stats = new GraphStats(
            NodeCount: slicedNodes.Length,
            EdgeCount: slicedEdges.Length,
            ContainmentEdges: slicedEdges.Count(e => e.EdgeKind == "containment"),
            CrossrefEdges: slicedEdges.Count(e => e.EdgeKind == "crossref"),
            UnresolvedRefs: source.Stats.UnresolvedRefs,
            CanonicalIdsAssigned: slicedNodes.Count(n => !string.IsNullOrWhiteSpace(n.CanonicalId)));

        return new GraphResult(source.Schema, source.RootId, slicedNodes, slicedEdges, stats);
    }

    private static GraphNode ToGraphNode(GraphNodeWorkItem item) =>
        new(
            item.LineageId,
            item.CanonicalId,
            item.Type,
            item.Name,
            item.ParentLineageId,
            item.SourcePath,
            item.Properties);
}
