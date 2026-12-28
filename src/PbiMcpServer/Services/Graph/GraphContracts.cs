using System.Text.Json;

namespace PbiMcpServer.Services.Graph;

public sealed record GraphNode(
    string LineageId,
    string? CanonicalId,
    string Type,
    string Name,
    string? ParentLineageId,
    string SourcePath,
    Dictionary<string, object?> Properties);

public sealed record GraphEdge(
    string FromLineageId,
    string ToLineageId,
    string Relationship,
    string? Via,
    string EdgeKind);

public sealed record GraphStats(
    int NodeCount,
    int EdgeCount,
    int ContainmentEdges,
    int CrossrefEdges,
    int UnresolvedRefs,
    int CanonicalIdsAssigned);

public sealed record GraphResult(
    string Schema,
    string RootId,
    GraphNode[] Nodes,
    GraphEdge[] Edges,
    GraphStats Stats);

public sealed record HintFile(
    string SchemaName,
    string NodeIdentityField,
    string[] TypeDiscriminators,
    Dictionary<string, string>? ExternalIdentity,
    ExpressionFieldHint[] ExpressionFields);

public sealed record ExpressionFieldHint(
    string Path,
    TokenRule[]? Tokens,
    ForeignKeyRule? ForeignKey);

public sealed record TokenRule(
    string Regex,
    string Resolves,
    string Edge);

public sealed record ForeignKeyRule(
    string TargetPath,
    string Edge);

public sealed record NodeReference(
    string LineageId,
    string Type,
    string Name,
    string SourcePath);

public sealed record GraphBuildContext(
    IReadOnlyDictionary<string, GraphNodeWorkItem> NodesById,
    IReadOnlyList<GraphEdge> ContainmentEdges);

public sealed class GraphNodeWorkItem
{
    public required string LineageId { get; init; }
    public string? CanonicalId { get; set; }
    public required string Type { get; init; }
    public required string Name { get; init; }
    public string? ParentLineageId { get; init; }
    public required string SourcePath { get; init; }
    public required Dictionary<string, object?> Properties { get; init; }

    public JsonElement? RawObject { get; init; }
    public Dictionary<string, string> AncestorIdsByType { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}
