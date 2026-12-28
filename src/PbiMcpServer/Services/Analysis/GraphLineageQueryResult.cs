using System.Collections.Generic;

namespace PbiMcpServer.Services.Analysis;

public class NodeRef
{
    public string Id { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
}

public class PageDependenciesResult
{
    public string PageId { get; set; } = string.Empty;
    public string PageName { get; set; } = string.Empty;
    public List<NodeRef> Columns { get; set; } = new();
    public List<NodeRef> Measures { get; set; } = new();
    public List<NodeRef> Tables { get; set; } = new();
    public List<NodeRef> Relationships { get; set; } = new();
    public List<NodeRef> Other { get; set; } = new();
    public int Total => Columns.Count + Measures.Count + Tables.Count + Relationships.Count + Other.Count;
}

public class UnusedItemsResult
{
    public List<NodeRef> Columns { get; set; } = new();
    public List<NodeRef> Tables { get; set; } = new();
    public List<NodeRef> Measures { get; set; } = new();
    public int TotalColumns => Columns.Count;
    public int TotalTables => Tables.Count;
    public int TotalMeasures => Measures.Count;
}

public class ImpactAnalysisResult
{
    public NodeRef Target { get; set; } = new();
    public List<NodeRef> ImpactedPages { get; set; } = new();
    public List<NodeRef> ImpactedMeasures { get; set; } = new();
    public List<NodeRef> ImpactedColumns { get; set; } = new();
    public List<NodeRef> ImpactedTables { get; set; } = new();
    public List<NodeRef> ImpactedRelationships { get; set; } = new();
    public List<NodeRef> Other { get; set; } = new();
    public int TotalImpact =>
        ImpactedPages.Count +
        ImpactedMeasures.Count +
        ImpactedColumns.Count +
        ImpactedTables.Count +
        ImpactedRelationships.Count +
        Other.Count;
}

public class LineageTraceResult
{
    public NodeRef Target { get; set; } = new();
    public List<NodeRef> Upstream { get; set; } = new();
    public List<NodeRef> Downstream { get; set; } = new();
}

