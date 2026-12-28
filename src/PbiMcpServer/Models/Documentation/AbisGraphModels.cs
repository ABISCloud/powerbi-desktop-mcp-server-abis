using System.Collections.Generic;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace PbiMcpServer.Models.Documentation;

public class AbisHealthResult
{
    public bool Success { get; set; }
    public string? Message { get; set; }
    public int? StatusCode { get; set; }
    public bool ToonReportReady { get; set; }
    public int ToonReportWorkspaceCount { get; set; }
    public string? ToonReportCurrentWorkspaceId { get; set; }
}

public class AbisSliceResult
{
    public string SliceName { get; set; } = string.Empty;
    public bool Success { get; set; }
    public int? StatusCode { get; set; }
    public bool Locked { get; set; }
    public JsonNode? Data { get; set; }
    public string? Error { get; set; }
    public string? Warning { get; set; }
}

public class AbisGraphQueryResult
{
    public bool Success { get; set; }
    public int? StatusCode { get; set; }
    public JsonNode? Data { get; set; }
    public string? Error { get; set; }
    public string? Warning { get; set; }
}

public class AbisGraphLineageResult
{
    public bool Success { get; set; }
    public int? StatusCode { get; set; }
    public JsonNode? Data { get; set; }
    public string? Error { get; set; }
    public string? Warning { get; set; }
}

public class AbisGraphQueryRequest
{
    public string WorkspaceId { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? NodeType { get; set; }
    public string? EdgeType { get; set; }
    /// <summary>
    /// Preferred over NodeType. Use canonical values: "table" | "column" | "measure" | "datasource" etc.
    /// Maps to standardized_type in the ABIS graph — never use raw source-specific type strings.
    /// </summary>
    public string? StandardizedType { get; set; }
    public List<AbisGraphPropertyFilter>? PropertyFilters { get; set; }
    public int? Limit { get; set; }
    public int? Offset { get; set; }
}

public class AbisGraphPropertyFilter
{
    public string Namespace { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Operator { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

public class AbisGraphLineageRequest
{
    public string WorkspaceId { get; set; } = string.Empty;
    public string NodeId { get; set; } = string.Empty;
    public string Direction { get; set; } = string.Empty;
    public List<string>? NodeTypeFilter { get; set; }
}

public class AbisGraphEnrichRequest
{
    public string WorkspaceId { get; set; } = string.Empty;
    public string? GraphId { get; set; }
    public string Operation { get; set; } = "write";
    public List<AbisGraphEnrichment> Enrichments { get; set; } = new();
    public string? AgentHint { get; set; }
}

public class AbisGraphEnrichment
{
    public string EntityId { get; set; } = string.Empty;
    public string EntityType { get; set; } = "node";
    [JsonPropertyName("ai_property")]
    public string? AiProperty { get; set; }
    [JsonPropertyName("ai_tags")]
    public List<string>? AiTags { get; set; }
}

/// <summary>
/// Input spec for bulk node-ID resolution.
/// Uses only canonical ABIS graph fields — never source-specific property keys
/// like tname, tableName, from_table, etc.
/// </summary>
public class AbisNodeResolveSpec
{
    /// <summary>Standardized node type: "table" | "column" | "measure" (lowercase).</summary>
    public string StandardizedType { get; set; } = string.Empty;

    /// <summary>
    /// Node label as stored in the graph.
    /// • Table   → the table name, e.g. "dim_Filialen"
    /// • Column  → "ColName (TableName)", e.g. "Aktiv (dim_SB_Geraete)"
    /// • Measure → the measure name
    /// </summary>
    public string Label { get; set; } = string.Empty;
}

/// <summary>One resolved (or unresolved) node from a bulk-resolve response.</summary>
public class AbisResolvedNode
{
    public string StandardizedType { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    /// <summary>Null when the node was not found in the graph.</summary>
    public string? NodeId { get; set; }
}

/// <summary>Response from /mcp/graph/resolve-nodes-bulk.</summary>
public class AbisResolveNodesBulkResult
{
    public bool Success { get; set; }
    public IReadOnlyList<AbisResolvedNode> Resolved { get; set; } = Array.Empty<AbisResolvedNode>();
    public int ResolvedCount => Resolved.Count(r => r.NodeId != null);
    public int UnresolvedCount => Resolved.Count(r => r.NodeId == null);
    public string? Error { get; set; }
}
