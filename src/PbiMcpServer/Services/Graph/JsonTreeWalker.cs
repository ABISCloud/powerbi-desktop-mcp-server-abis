using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PbiMcpServer.Services.Graph;

public sealed class JsonTreeWalker
{
    public (IReadOnlyDictionary<string, GraphNodeWorkItem> nodesById, IReadOnlyList<GraphEdge> containmentEdges, string rootId) Build(
        JsonElement root,
        string rootIdentity,
        HintFile? hints = null)
    {
        if (root.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Graph inference expects a JSON object at the root.");

        var nodeIdentityField = hints?.NodeIdentityField ?? "name";
        var typeDiscriminators = hints?.TypeDiscriminators ?? Array.Empty<string>();

        var nodesById = new Dictionary<string, GraphNodeWorkItem>(StringComparer.Ordinal);
        var edges = new List<GraphEdge>();

        // Root node is always treated as Report-like document root.
        var rootType = "Report";
        var rootLineageId = BuildHashId(rootType, rootIdentity, string.Empty);
        var rootNode = CreateNode(
            element: root,
            inferredType: rootType,
            sourcePath: "$",
            parentLineageId: null,
            rootIdentityField: nodeIdentityField,
            typeDiscriminators: typeDiscriminators,
            ancestorIdsByType: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
            forcedIdentity: rootIdentity,
            forcedLineageId: rootLineageId);

        nodesById[rootNode.LineageId] = rootNode;

        WalkObjectChildren(
            parentObject: root,
            parentNode: rootNode,
            parentPath: "$",
            nodeIdentityField: nodeIdentityField,
            typeDiscriminators: typeDiscriminators,
            nodesById: nodesById,
            containmentEdges: edges);

        return (nodesById, edges, rootNode.LineageId);
    }

    private static void WalkObjectChildren(
        JsonElement parentObject,
        GraphNodeWorkItem parentNode,
        string parentPath,
        string nodeIdentityField,
        IReadOnlyCollection<string> typeDiscriminators,
        Dictionary<string, GraphNodeWorkItem> nodesById,
        List<GraphEdge> containmentEdges)
    {
        foreach (var property in parentObject.EnumerateObject())
        {
            var childPath = $"{parentPath}.{property.Name}";
            var relationship = $"HAS_{ToUpperSnake(property.Name)}";

            switch (property.Value.ValueKind)
            {
                case JsonValueKind.Object:
                {
                    var child = CreateChildNode(
                        element: property.Value,
                        parentNode: parentNode,
                        sourcePath: childPath,
                        inferredType: ToSingularPascal(property.Name),
                        nodeIdentityField: nodeIdentityField,
                        typeDiscriminators: typeDiscriminators);

                    AddNode(nodesById, child);
                    containmentEdges.Add(new GraphEdge(parentNode.LineageId, child.LineageId, relationship, null, "containment"));
                    WalkObjectChildren(property.Value, child, childPath, nodeIdentityField, typeDiscriminators, nodesById, containmentEdges);
                    break;
                }
                case JsonValueKind.Array:
                {
                    var index = 0;
                    foreach (var item in property.Value.EnumerateArray())
                    {
                        var itemPath = $"{childPath}[{index}]";
                        if (item.ValueKind == JsonValueKind.Object)
                        {
                            var child = CreateChildNode(
                                element: item,
                                parentNode: parentNode,
                                sourcePath: itemPath,
                                inferredType: ToSingularPascal(property.Name),
                                nodeIdentityField: nodeIdentityField,
                                typeDiscriminators: typeDiscriminators);
                            AddNode(nodesById, child);
                            containmentEdges.Add(new GraphEdge(parentNode.LineageId, child.LineageId, relationship, null, "containment"));
                            WalkObjectChildren(item, child, itemPath, nodeIdentityField, typeDiscriminators, nodesById, containmentEdges);
                        }

                        index++;
                    }

                    break;
                }
            }
        }
    }

    private static GraphNodeWorkItem CreateChildNode(
        JsonElement element,
        GraphNodeWorkItem parentNode,
        string sourcePath,
        string inferredType,
        string nodeIdentityField,
        IReadOnlyCollection<string> typeDiscriminators)
    {
        var ancestorIds = new Dictionary<string, string>(parentNode.AncestorIdsByType, StringComparer.OrdinalIgnoreCase)
        {
            [parentNode.Type] = parentNode.LineageId
        };

        return CreateNode(
            element,
            inferredType,
            sourcePath,
            parentNode.LineageId,
            nodeIdentityField,
            typeDiscriminators,
            ancestorIds,
            forcedIdentity: null,
            forcedLineageId: null);
    }

    private static GraphNodeWorkItem CreateNode(
        JsonElement element,
        string inferredType,
        string sourcePath,
        string? parentLineageId,
        string rootIdentityField,
        IReadOnlyCollection<string> typeDiscriminators,
        Dictionary<string, string> ancestorIdsByType,
        string? forcedIdentity,
        string? forcedLineageId)
    {
        var properties = ExtractObjectProperties(element);
        var type = ResolveType(element, inferredType, typeDiscriminators);
        var identityValue = forcedIdentity ?? ResolveIdentityValue(element, properties, rootIdentityField);
        var lineageId = forcedLineageId ?? BuildHashId(type, identityValue, parentLineageId ?? string.Empty);
        var name = ResolveNodeName(properties, identityValue, type);

        return new GraphNodeWorkItem
        {
            LineageId = lineageId,
            Type = type,
            Name = name,
            ParentLineageId = parentLineageId,
            SourcePath = sourcePath,
            Properties = properties,
            RawObject = element.Clone(),
            AncestorIdsByType = ancestorIdsByType
        };
    }

    private static void AddNode(Dictionary<string, GraphNodeWorkItem> nodesById, GraphNodeWorkItem node)
    {
        if (nodesById.ContainsKey(node.LineageId))
            throw new InvalidOperationException($"lineageId collision detected for '{node.LineageId}' at '{node.SourcePath}'.");
        nodesById[node.LineageId] = node;
    }

    private static string ResolveType(JsonElement element, string inferredType, IReadOnlyCollection<string> typeDiscriminators)
    {
        // Only use discriminator when parent-key inference is weak.
        var useDiscriminator = inferredType.Equals("Item", StringComparison.OrdinalIgnoreCase)
            || inferredType.Equals("Object", StringComparison.OrdinalIgnoreCase);
        if (!useDiscriminator)
            return inferredType;

        foreach (var discriminator in typeDiscriminators)
        {
            if (!TryGetPropertyCaseInsensitive(element, discriminator, out var discriminatorProp))
                continue;
            if (discriminatorProp.ValueKind != JsonValueKind.String)
                continue;

            var resolved = discriminatorProp.GetString();
            if (!string.IsNullOrWhiteSpace(resolved))
                return ToPascal(resolved);
        }

        return inferredType;
    }

    private static Dictionary<string, object?> ExtractObjectProperties(JsonElement element)
    {
        var properties = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array)
                continue;
            properties[property.Name] = ToPrimitive(property.Value);
        }

        return properties;
    }

    private static string ResolveIdentityValue(JsonElement element, IReadOnlyDictionary<string, object?> properties, string nodeIdentityField)
    {
        if (TryGetPropertyCaseInsensitive(element, nodeIdentityField, out var identityProp) && identityProp.ValueKind == JsonValueKind.String)
        {
            var identity = identityProp.GetString();
            if (!string.IsNullOrWhiteSpace(identity))
                return identity.Trim();
        }

        if (TryGetPropertyCaseInsensitive(element, "name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
        {
            var name = nameProp.GetString();
            if (!string.IsNullOrWhiteSpace(name))
                return name.Trim();
        }

        var firstStringProperty = properties.FirstOrDefault(p => p.Value is string s && !string.IsNullOrWhiteSpace(s));
        if (!string.IsNullOrWhiteSpace(firstStringProperty.Key) && firstStringProperty.Value is string stringValue)
            return stringValue.Trim();

        // Deterministic fallback identity from scalar property bag.
        var stablePropPayload = string.Join("|", properties
            .OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kvp => $"{kvp.Key}={kvp.Value?.ToString() ?? "null"}"));

        return string.IsNullOrEmpty(stablePropPayload)
            ? "anonymous"
            : stablePropPayload;
    }

    private static string ResolveNodeName(IReadOnlyDictionary<string, object?> properties, string identityValue, string type)
    {
        if (properties.TryGetValue("Name", out var value) && value is string explicitName && !string.IsNullOrWhiteSpace(explicitName))
            return explicitName;
        if (properties.TryGetValue("name", out var valueLower) && valueLower is string explicitNameLower && !string.IsNullOrWhiteSpace(explicitNameLower))
            return explicitNameLower;
        if (!string.IsNullOrWhiteSpace(identityValue))
            return identityValue;
        return type;
    }

    public static string BuildHashId(string type, string identity, string parentLineageId)
    {
        var payload = $"{type}:{identity}|{parentLineageId}";
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(bytes).ToLowerInvariant()[..16];
    }

    private static object? ToPrimitive(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number when value.TryGetInt64(out var l) => l,
            JsonValueKind.Number when value.TryGetDecimal(out var d) => d,
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => value.GetRawText()
        };
    }

    private static bool TryGetPropertyCaseInsensitive(JsonElement element, string propertyName, out JsonElement value)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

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

    private static string ToSingularPascal(string raw)
    {
        var pascal = ToPascal(raw);
        if (pascal.EndsWith("ies", true, CultureInfo.InvariantCulture) && pascal.Length > 3)
            return pascal[..^3] + "y";
        if (pascal.EndsWith("sses", true, CultureInfo.InvariantCulture) && pascal.Length > 4)
            return pascal[..^2];
        if (pascal.EndsWith("s", true, CultureInfo.InvariantCulture) && pascal.Length > 1 && !pascal.EndsWith("ss", true, CultureInfo.InvariantCulture))
            return pascal[..^1];
        return pascal;
    }

    private static string ToPascal(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "Item";

        var parts = raw
            .Replace("-", "_", StringComparison.Ordinal)
            .Split('_', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
            return "Item";

        var builder = new StringBuilder();
        foreach (var part in parts)
        {
            if (part.Length == 0)
                continue;
            builder.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1)
                builder.Append(part[1..]);
        }

        return builder.Length == 0 ? "Item" : builder.ToString();
    }

    private static string ToUpperSnake(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "ITEM";

        var builder = new StringBuilder();
        for (var i = 0; i < raw.Length; i++)
        {
            var c = raw[i];
            if (char.IsUpper(c) && i > 0 && raw[i - 1] != '_')
                builder.Append('_');
            if (c == '-' || c == ' ')
                builder.Append('_');
            else
                builder.Append(char.ToUpperInvariant(c));
        }

        return builder.ToString().Replace("__", "_", StringComparison.Ordinal);
    }
}
