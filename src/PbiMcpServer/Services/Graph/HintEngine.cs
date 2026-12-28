using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PbiMcpServer.Services.Graph;

public sealed record HintEngineResult(
    IReadOnlyList<GraphEdge> CrossReferenceEdges,
    int UnresolvedRefs,
    int CanonicalIdsAssigned);

public sealed class HintEngine
{
    private static readonly Regex PlaceholderRegex = new(@"\{([^}]+)\}", RegexOptions.Compiled);

    public HintEngineResult Apply(
        JsonElement root,
        Dictionary<string, GraphNodeWorkItem> nodesById,
        IReadOnlyList<GraphEdge> containmentEdges,
        HintFile hints)
    {
        var crossRefEdges = new List<GraphEdge>();
        var unresolvedRefs = 0;
        var pathToNode = nodesById.Values.ToDictionary(n => n.SourcePath, StringComparer.Ordinal);

        var fieldIndex = BuildFieldIndex(nodesById);
        var formulaByName = BuildTypeNameIndex(nodesById, "Formula");
        var parameterByName = BuildTypeNameIndex(nodesById, "Parameter");

        foreach (var expressionField in hints.ExpressionFields)
        {
            var matches = EvaluatePath(root, expressionField.Path);
            if (matches.Count == 0)
                continue;

            if (expressionField.Tokens is { Length: > 0 })
            {
                foreach (var match in matches)
                {
                    if (!pathToNode.TryGetValue(match.OwnerPath, out var sourceNode))
                        continue;
                    if (string.IsNullOrWhiteSpace(match.Value))
                        continue;

                    foreach (var tokenRule in expressionField.Tokens)
                    {
                        var regex = new Regex(tokenRule.Regex, RegexOptions.Compiled);
                        foreach (Match tokenMatch in regex.Matches(match.Value))
                        {
                            if (!tokenMatch.Success)
                                continue;

                            var tokenValue = tokenMatch.Groups.Count > 1
                                ? tokenMatch.Groups[1].Value.Trim()
                                : tokenMatch.Value.Trim();

                            if (string.IsNullOrWhiteSpace(tokenValue))
                                continue;

                            if (TryResolveTarget(tokenRule.Resolves, tokenValue, fieldIndex, formulaByName, parameterByName, out var targetNode))
                            {
                                crossRefEdges.Add(new GraphEdge(
                                    sourceNode.LineageId,
                                    targetNode.LineageId,
                                    tokenRule.Edge,
                                    tokenMatch.Value,
                                    "crossref"));
                            }
                            else
                            {
                                unresolvedRefs++;
                            }
                        }
                    }
                }
            }

            if (expressionField.ForeignKey is not null)
            {
                var targetMatches = EvaluatePath(root, expressionField.ForeignKey.TargetPath);
                var targetValueToNode = new Dictionary<string, GraphNodeWorkItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var targetMatch in targetMatches)
                {
                    if (!pathToNode.TryGetValue(targetMatch.OwnerPath, out var targetNode))
                        continue;
                    if (string.IsNullOrWhiteSpace(targetMatch.Value))
                        continue;
                    targetValueToNode[targetMatch.Value.Trim()] = targetNode;
                }

                foreach (var sourceMatch in matches)
                {
                    if (!pathToNode.TryGetValue(sourceMatch.OwnerPath, out var sourceNode))
                        continue;
                    if (string.IsNullOrWhiteSpace(sourceMatch.Value))
                        continue;

                    var key = sourceMatch.Value.Trim();
                    if (targetValueToNode.TryGetValue(key, out var targetNode))
                    {
                        crossRefEdges.Add(new GraphEdge(
                            sourceNode.LineageId,
                            targetNode.LineageId,
                            expressionField.ForeignKey.Edge,
                            key,
                            "crossref"));
                    }
                    else
                    {
                        unresolvedRefs++;
                    }
                }
            }
        }

        var canonicalIdsAssigned = ApplyCanonicalIdentities(nodesById, containmentEdges, hints);

        var distinctEdges = crossRefEdges
            .DistinctBy(e => (e.FromLineageId, e.ToLineageId, e.Relationship, e.Via))
            .OrderBy(e => e.FromLineageId, StringComparer.Ordinal)
            .ThenBy(e => e.ToLineageId, StringComparer.Ordinal)
            .ThenBy(e => e.Relationship, StringComparer.Ordinal)
            .ThenBy(e => e.Via, StringComparer.Ordinal)
            .ToList();

        return new HintEngineResult(distinctEdges, unresolvedRefs, canonicalIdsAssigned);
    }

    private static bool TryResolveTarget(
        string resolves,
        string tokenValue,
        IReadOnlyDictionary<string, GraphNodeWorkItem> fieldIndex,
        IReadOnlyDictionary<string, GraphNodeWorkItem> formulaByName,
        IReadOnlyDictionary<string, GraphNodeWorkItem> parameterByName,
        out GraphNodeWorkItem targetNode)
    {
        switch (resolves)
        {
            case "Field":
                if (fieldIndex.TryGetValue(tokenValue, out targetNode))
                    return true;

                // Fallback: token is just field name, no alias qualifier.
                var bare = tokenValue.Contains('.', StringComparison.Ordinal)
                    ? tokenValue[(tokenValue.IndexOf('.', StringComparison.Ordinal) + 1)..]
                    : tokenValue;
                if (fieldIndex.TryGetValue($"*.{bare}", out targetNode))
                    return true;
                break;

            case "Formula":
                if (formulaByName.TryGetValue(tokenValue, out targetNode))
                    return true;
                break;

            case "Parameter":
                if (parameterByName.TryGetValue(tokenValue, out targetNode))
                    return true;
                break;
        }

        targetNode = null!;
        return false;
    }

    private static Dictionary<string, GraphNodeWorkItem> BuildFieldIndex(IReadOnlyDictionary<string, GraphNodeWorkItem> nodesById)
    {
        var fieldIndex = new Dictionary<string, GraphNodeWorkItem>(StringComparer.OrdinalIgnoreCase);

        foreach (var node in nodesById.Values.Where(n => n.Type.Equals("Field", StringComparison.OrdinalIgnoreCase)))
        {
            if (!node.AncestorIdsByType.TryGetValue("Table", out var tableId))
                continue;
            if (!nodesById.TryGetValue(tableId, out var tableNode))
                continue;
            if (!TryGetPropertyString(tableNode.Properties, "Alias", out var alias))
                continue;

            fieldIndex[$"{alias}.{node.Name}"] = node;
            // Bare-name index used only as fallback when alias is omitted.
            fieldIndex[$"*.{node.Name}"] = node;
        }

        return fieldIndex;
    }

    private static Dictionary<string, GraphNodeWorkItem> BuildTypeNameIndex(
        IReadOnlyDictionary<string, GraphNodeWorkItem> nodesById,
        string type)
    {
        var index = new Dictionary<string, GraphNodeWorkItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in nodesById.Values.Where(n => n.Type.Equals(type, StringComparison.OrdinalIgnoreCase)))
            index[node.Name] = node;
        return index;
    }

    private static int ApplyCanonicalIdentities(
        Dictionary<string, GraphNodeWorkItem> nodesById,
        IReadOnlyList<GraphEdge> containmentEdges,
        HintFile hints)
    {
        if (hints.ExternalIdentity is null || hints.ExternalIdentity.Count == 0)
            return 0;

        var childrenByParent = containmentEdges
            .GroupBy(e => e.FromLineageId, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.ToLineageId).ToList(),
                StringComparer.Ordinal);

        var assigned = 0;
        foreach (var node in nodesById.Values)
        {
            if (!hints.ExternalIdentity.TryGetValue(node.Type, out var template))
                continue;

            var value = ResolveTemplate(template, node, nodesById, childrenByParent);
            if (string.IsNullOrWhiteSpace(value))
                continue;

            node.CanonicalId = ComputeCanonicalId(node.Type, value);
            assigned++;
        }

        return assigned;
    }

    private static string? ResolveTemplate(
        string template,
        GraphNodeWorkItem node,
        IReadOnlyDictionary<string, GraphNodeWorkItem> nodesById,
        IReadOnlyDictionary<string, List<string>> childrenByParent)
    {
        var builder = new StringBuilder(template);
        var matches = PlaceholderRegex.Matches(template);
        foreach (Match match in matches)
        {
            if (!match.Success)
                continue;

            var expression = match.Groups[1].Value.Trim();
            var resolved = ResolvePlaceholder(expression, node, nodesById, childrenByParent);
            if (string.IsNullOrWhiteSpace(resolved))
                return null;

            builder.Replace(match.Value, resolved);
        }

        return builder.ToString();
    }

    private static string? ResolvePlaceholder(
        string expression,
        GraphNodeWorkItem node,
        IReadOnlyDictionary<string, GraphNodeWorkItem> nodesById,
        IReadOnlyDictionary<string, List<string>> childrenByParent)
    {
        var parts = expression.Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2)
            return null;

        var typeToken = parts[0];
        var propertyToken = parts[1];

        GraphNodeWorkItem? sourceNode = null;
        if (typeToken.Equals("this", StringComparison.OrdinalIgnoreCase))
        {
            sourceNode = node;
        }
        else if (typeToken.Equals(node.Type, StringComparison.OrdinalIgnoreCase))
        {
            sourceNode = node;
        }
        else if (node.AncestorIdsByType.TryGetValue(typeToken, out var ancestorId) && nodesById.TryGetValue(ancestorId, out var ancestorNode))
        {
            sourceNode = ancestorNode;
        }
        else if (typeToken.Equals("ConnectionInfo", StringComparison.OrdinalIgnoreCase) &&
                 node.AncestorIdsByType.TryGetValue("DataSource", out var dataSourceId) &&
                 childrenByParent.TryGetValue(dataSourceId, out var childIds))
        {
            sourceNode = childIds
                .Select(id => nodesById.TryGetValue(id, out var candidate) ? candidate : null)
                .FirstOrDefault(candidate => candidate is not null && candidate.Type.Equals("ConnectionInfo", StringComparison.OrdinalIgnoreCase));
        }

        if (sourceNode is null)
            return null;

        if (propertyToken.Equals("name", StringComparison.OrdinalIgnoreCase))
            return sourceNode.Name;
        if (propertyToken.Equals("type", StringComparison.OrdinalIgnoreCase))
            return sourceNode.Type;

        return TryGetPropertyString(sourceNode.Properties, propertyToken, out var value) ? value : null;
    }

    private static bool TryGetPropertyString(IReadOnlyDictionary<string, object?> properties, string key, out string value)
    {
        foreach (var kvp in properties)
        {
            if (!kvp.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                continue;
            if (kvp.Value is null)
                break;
            value = kvp.Value.ToString() ?? string.Empty;
            return !string.IsNullOrWhiteSpace(value);
        }

        value = string.Empty;
        return false;
    }

    private static string ComputeCanonicalId(string type, string identity)
    {
        var payload = $"{type}:{identity}|";
        var bytes = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes).ToLowerInvariant()[..16];
    }

    private static List<PathMatch> EvaluatePath(JsonElement root, string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.StartsWith("$.", StringComparison.Ordinal))
            return new List<PathMatch>();

        var segments = path[2..].Split('.', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var contexts = new List<PathContext> { new(root, "$") };

        foreach (var segment in segments)
        {
            var next = new List<PathContext>();
            var isArray = segment.EndsWith("[*]", StringComparison.Ordinal);
            var propertyName = isArray ? segment[..^3] : segment;

            foreach (var context in contexts)
            {
                if (context.Element.ValueKind != JsonValueKind.Object)
                    continue;
                if (!TryGetPropertyCaseInsensitive(context.Element, propertyName, out var prop))
                    continue;

                if (isArray)
                {
                    if (prop.ValueKind != JsonValueKind.Array)
                        continue;
                    var i = 0;
                    foreach (var item in prop.EnumerateArray())
                    {
                        next.Add(new PathContext(item, $"{context.Path}.{propertyName}[{i}]"));
                        i++;
                    }
                }
                else
                {
                    next.Add(new PathContext(prop, $"{context.Path}.{propertyName}"));
                }
            }

            contexts = next;
        }

        var matches = new List<PathMatch>();
        foreach (var context in contexts)
        {
            if (context.Element.ValueKind != JsonValueKind.String)
                continue;

            var ownerPath = ExtractOwnerPath(context.Path);
            matches.Add(new PathMatch(ownerPath, context.Path, context.Element.GetString() ?? string.Empty));
        }

        return matches;
    }

    private static string ExtractOwnerPath(string valuePath)
    {
        var idx = valuePath.LastIndexOf('.');
        return idx <= 0 ? "$" : valuePath[..idx];
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.TryGetProperty(propertyName, out value))
            return true;
        foreach (var prop in element.EnumerateObject())
        {
            if (prop.Name.Equals(propertyName, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private readonly record struct PathContext(JsonElement Element, string Path);

    private readonly record struct PathMatch(string OwnerPath, string ValuePath, string Value);
}
