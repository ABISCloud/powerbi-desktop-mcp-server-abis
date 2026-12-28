using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using PbiMcpServer.Models.Documentation.Diagram;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Diagram;

/// <summary>
/// Generates Mermaid diagrams describing data source → staging → model → measures flows.
/// </summary>
public class DataflowDiagramGenerator
{
    private readonly GraphLineagePythonExtractor _lineageExtractor;

    public DataflowDiagramGenerator(GraphLineagePythonExtractor? lineageExtractor = null)
    {
        _lineageExtractor = lineageExtractor ?? new GraphLineagePythonExtractor();
    }

    public async Task<DataflowDiagram> GenerateAsync(
        IEnumerable<DataSourceInfo> sources,
        IEnumerable<string> modelTables,
        IDictionary<string, IEnumerable<string>> measureDependencies,
        JsonElement? graphLineageSlice = null,
        string layout = "LR")
    {
        if (sources == null) throw new ArgumentNullException(nameof(sources));
        if (modelTables == null) throw new ArgumentNullException(nameof(modelTables));
        if (measureDependencies == null) throw new ArgumentNullException(nameof(measureDependencies));

        var diagram = new DataflowDiagram { Layout = layout };
        var sb = new StringBuilder();
        sb.AppendLine($"flowchart {layout}");

        // Prefer lineage graph when available
        GraphLineageResult? lineage = null;
        if (graphLineageSlice.HasValue)
        {
            lineage = await _lineageExtractor.ExtractAsync(graphLineageSlice.Value);
        }

        // Sources
        foreach (var source in sources)
        {
            var id = SanitizeId($"src_{source.SourceType}_{source.ConnectionTarget}");
            diagram.Sources.Add(new DataSourceNode(id, $"{source.ConnectionTarget}", source.SourceType));
            sb.AppendLine($"    {id}[(\"{Escape(source.ConnectionTarget)}\")];");
        }

        // Tables from model metadata
        var modelTableList = modelTables.ToList();
        foreach (var table in modelTableList)
        {
            var id = SanitizeId($"tbl_{table}");
            diagram.Tables.Add(new TableNode(id, table));
            sb.AppendLine($"    {id}[{Escape(table)}];");
        }

        // Tables from lineage nodes (if present)
        if (lineage != null)
        {
            foreach (var node in lineage.Nodes)
            {
                var id = SanitizeId($"ln_{node}");
                if (!diagram.Tables.Any(t => t.Id == id))
                {
                    diagram.Tables.Add(new TableNode(id, node));
                    sb.AppendLine($"    {id}[{Escape(node)}];");
                }
            }

            foreach (var edge in lineage.Edges)
            {
                var fromId = SanitizeId($"ln_{edge.From}");
                var toId = SanitizeId($"ln_{edge.To}");
                sb.AppendLine($"    {fromId} --> {toId};");
                diagram.Edges.Add(new DataflowEdge(fromId, toId));
            }
        }

        // Edges: source -> table by matching table names
        foreach (var source in sources)
        {
            var srcId = SanitizeId($"src_{source.SourceType}_{source.ConnectionTarget}");
            var tableId = SanitizeId($"tbl_{source.TableName}");
            sb.AppendLine($"    {srcId} --> {tableId};");
            diagram.Edges.Add(new DataflowEdge(srcId, tableId));
        }

        // Measures
        foreach (var measure in measureDependencies)
        {
            var measureId = SanitizeId($"msr_{measure.Key}");
            diagram.Measures.Add(new MeasureNode(measureId, measure.Key, measure.Value));
            sb.AppendLine($"    {measureId}((\"{Escape(measure.Key)}\"));");

            foreach (var dep in measure.Value)
            {
                var tableId = SanitizeId($"tbl_{dep}");
                sb.AppendLine($"    {tableId} --> {measureId};");
                diagram.Edges.Add(new DataflowEdge(tableId, measureId));
            }
        }

        diagram.MermaidCode = sb.ToString();
        return diagram;
    }

    private static string SanitizeId(string raw)
    {
        var sanitized = new string(raw.Where(char.IsLetterOrDigit).ToArray());
        return string.IsNullOrWhiteSpace(sanitized) ? "node" + Guid.NewGuid().ToString("N") : sanitized;
    }

    private static string Escape(string value) =>
        value.Replace("\"", "'").Replace("\n", " ").Replace("\r", " ");
}
