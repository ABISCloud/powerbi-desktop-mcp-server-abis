using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Diagram;

public class DataflowDiagram
{
    public string MermaidCode { get; set; } = string.Empty;
    public string Layout { get; set; } = "LR";
    public IList<DataSourceNode> Sources { get; set; } = new List<DataSourceNode>();
    public IList<TableNode> Tables { get; set; } = new List<TableNode>();
    public IList<MeasureNode> Measures { get; set; } = new List<MeasureNode>();
    public IList<DataflowEdge> Edges { get; set; } = new List<DataflowEdge>();
}

public record DataSourceNode(string Id, string Label, string SourceType);
public record TableNode(string Id, string Label, string? SourceType = null);
public record MeasureNode(string Id, string Label, IEnumerable<string>? DependsOnTables = null);
public record DataflowEdge(string FromId, string ToId, string? Label = null);
