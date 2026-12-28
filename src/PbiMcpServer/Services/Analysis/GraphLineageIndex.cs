using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PbiMcpServer.Services.Analysis;

public class GraphNode
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public List<string> Upstream { get; init; } = new();
    public List<string> Downstream { get; init; } = new();
}

/// <summary>
/// Represents a naming collision where a measure and column share the same label.
/// </summary>
public class LabelCollision
{
    public required string Label { get; init; }
    public required string MeasureId { get; init; }
    public required string ColumnId { get; init; }
}

public class GraphLineageIndex
{
    public Dictionary<string, GraphNode> NodesById { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, GraphNode> NodesByLabel { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, List<GraphNode>> NodesByType { get; } = new(StringComparer.OrdinalIgnoreCase);
    
    /// <summary>
    /// Multi-value dictionary: label -> list of nodes with that label (for disambiguation).
    /// Used when multiple nodes (e.g., a measure and column) share the same label.
    /// </summary>
    public Dictionary<string, List<GraphNode>> NodesByLabelMulti { get; } = new(StringComparer.OrdinalIgnoreCase);
    
    /// <summary>
    /// Detected naming collisions where measures and columns share the same label.
    /// These can cause false circular dependency detection.
    /// </summary>
    public List<LabelCollision> LabelCollisions { get; } = new();

    public HashSet<string> ReportPageIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ColumnIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> MeasureIds { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> TableIds { get; } = new(StringComparer.OrdinalIgnoreCase);

    public static GraphLineageIndex Parse(JsonElement root)
    {
        if (!root.TryGetProperty("dependencyIndex", out var depIndex))
        {
            throw new InvalidOperationException("graphLineage slice missing required property 'dependencyIndex'.");
        }

        if (!depIndex.TryGetProperty("nodes", out var nodesElement) || nodesElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException("graphLineage slice missing required property 'dependencyIndex.nodes'.");
        }

        var index = new GraphLineageIndex();

        foreach (var nodeProperty in nodesElement.EnumerateObject())
        {
            var nodeElement = nodeProperty.Value;

            var id = ReadString(nodeElement, "n") ?? nodeProperty.Name;
            if (string.IsNullOrWhiteSpace(id))
            {
                throw new InvalidOperationException("Encountered node with empty id in graphLineage slice.");
            }

            var label = ReadString(nodeElement, "l") ?? id;
            var type = ReadString(nodeElement, "t") ?? "unknown";

            var upstream = ReadArray(nodeElement, "u");
            var downstream = ReadArray(nodeElement, "d");

            var node = new GraphNode
            {
                Id = id,
                Label = label,
                Type = type,
                Upstream = upstream,
                Downstream = downstream
            };

            if (!index.NodesById.TryAdd(id, node))
            {
                throw new InvalidOperationException($"Duplicate node id detected in graphLineage slice: '{id}'.");
            }

            // For label lookup we keep first occurrence; if duplicate labels exist, callers must handle ambiguity
            if (!index.NodesByLabel.ContainsKey(label))
            {
                index.NodesByLabel[label] = node;
            }
            
            // Multi-value label dictionary for disambiguation
            if (!index.NodesByLabelMulti.TryGetValue(label, out var labelNodes))
            {
                labelNodes = new List<GraphNode>();
                index.NodesByLabelMulti[label] = labelNodes;
            }
            labelNodes.Add(node);

            if (!index.NodesByType.TryGetValue(type, out var list))
            {
                list = new List<GraphNode>();
                index.NodesByType[type] = list;
            }
            list.Add(node);

            switch (type)
            {
                case "ReportPage":
                    index.ReportPageIds.Add(id);
                    break;
                case "Column":
                    index.ColumnIds.Add(id);
                    break;
                case "Measure":
                    index.MeasureIds.Add(id);
                    break;
                case "Table":
                case "m":
                    index.TableIds.Add(id);
                    break;
            }
        }

        // Detect label collisions between measures and columns
        // These can cause false circular dependency detection (Bug #005)
        foreach (var kvp in index.NodesByLabelMulti)
        {
            var nodes = kvp.Value;
            if (nodes.Count <= 1) continue;

            var measures = nodes.Where(n => n.Type.Equals("Measure", StringComparison.OrdinalIgnoreCase)).ToList();
            var columns = nodes.Where(n => n.Type.Equals("Column", StringComparison.OrdinalIgnoreCase)).ToList();

            // If both a measure and column share the same label, record the collision
            if (measures.Count > 0 && columns.Count > 0)
            {
                foreach (var measure in measures)
                {
                    foreach (var column in columns)
                    {
                        index.LabelCollisions.Add(new LabelCollision
                        {
                            Label = kvp.Key,
                            MeasureId = measure.Id,
                            ColumnId = column.Id
                        });
                    }
                }
            }
        }

        return index;
    }

    public GraphNode GetNodeById(string id)
    {
        if (NodesById.TryGetValue(id, out var node))
        {
            return node;
        }
        throw new KeyNotFoundException($"Node id '{id}' was not found in graphLineage index.");
    }

    public GraphNode GetSingleNodeByLabel(string label)
    {
        if (NodesByLabel.TryGetValue(label, out var node))
        {
            return node;
        }

        // If exact label not found, attempt case-insensitive search across labels
        var matches = NodesById.Values
            .Where(n => n.Label.Equals(label, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new KeyNotFoundException($"Node label '{label}' was not found in graphLineage index."),
            _ => throw new InvalidOperationException($"Multiple nodes found with label '{label}'. Provide a more specific identifier.")
        };
    }

    /// <summary>
    /// Gets a node by label with type qualification to disambiguate when multiple nodes share the same label.
    /// This is critical for avoiding false circular dependency detection (Bug #005).
    /// </summary>
    /// <param name="label">The node label to search for.</param>
    /// <param name="expectedType">The expected node type (e.g., "Measure", "Column", "Table").</param>
    /// <returns>The matching node with the specified type.</returns>
    /// <exception cref="KeyNotFoundException">If no node with the given label and type is found.</exception>
    public GraphNode GetNodeByLabelAndType(string label, string expectedType)
    {
        if (!NodesByLabelMulti.TryGetValue(label, out var nodes) || nodes.Count == 0)
        {
            throw new KeyNotFoundException($"Node label '{label}' was not found in graphLineage index.");
        }

        var matchingNodes = nodes
            .Where(n => n.Type.Equals(expectedType, StringComparison.OrdinalIgnoreCase))
            .ToList();

        return matchingNodes.Count switch
        {
            1 => matchingNodes[0],
            0 => throw new KeyNotFoundException(
                $"Node with label '{label}' and type '{expectedType}' was not found. " +
                $"Found nodes with types: {string.Join(", ", nodes.Select(n => n.Type))}"),
            _ => throw new InvalidOperationException(
                $"Multiple nodes found with label '{label}' and type '{expectedType}'. IDs: {string.Join(", ", matchingNodes.Select(n => n.Id))}")
        };
    }

    /// <summary>
    /// Attempts to get a node by label and type without throwing exceptions.
    /// Returns null if no matching node is found.
    /// </summary>
    public GraphNode? TryGetNodeByLabelAndType(string label, string expectedType)
    {
        if (!NodesByLabelMulti.TryGetValue(label, out var nodes) || nodes.Count == 0)
        {
            return null;
        }

        return nodes.FirstOrDefault(n => n.Type.Equals(expectedType, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Gets all nodes with a given label (for cases where disambiguation is needed).
    /// </summary>
    public IReadOnlyList<GraphNode> GetAllNodesByLabel(string label)
    {
        if (NodesByLabelMulti.TryGetValue(label, out var nodes))
        {
            return nodes;
        }
        return Array.Empty<GraphNode>();
    }

    /// <summary>
    /// Checks if a label has a naming collision (same label used by different types).
    /// </summary>
    public bool HasLabelCollision(string label)
    {
        return LabelCollisions.Any(c => c.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Gets collision information for a label, if any.
    /// </summary>
    public LabelCollision? GetLabelCollision(string label)
    {
        return LabelCollisions.FirstOrDefault(c => c.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
    }

    private static string? ReadString(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var prop))
        {
            return null;
        }

        return prop.ValueKind switch
        {
            JsonValueKind.String => prop.GetString(),
            _ => null
        };
    }

    private static List<string> ReadArray(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var prop))
        {
            return new List<string>();
        }

        if (prop.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException($"Property '{property}' must be an array in graphLineage slice.");
        }

        var result = new List<string>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String)
            {
                var value = item.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    result.Add(value);
                }
            }
        }
        return result;
    }
}

