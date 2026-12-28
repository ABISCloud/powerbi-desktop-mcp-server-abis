using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace PbiMcpServer.Services.Documentation.Diagram;

/// <summary>
/// Uses Python to decode compressed CSSR lineage graphs (base64 + optional gzip) from ABIS graphLineage slice.
/// </summary>
public class GraphLineagePythonExtractor
{
    public async Task<GraphLineageResult> ExtractAsync(JsonElement graphLineageSlice)
    {
        if (!graphLineageSlice.TryGetProperty("compressedGraph", out var compressedGraph))
        {
            throw new InvalidOperationException("compressedGraph not found in graphLineage slice.");
        }

        // If CSR structure is present, parse directly without Python
        if (compressedGraph.TryGetProperty("csr", out var csrElement))
        {
            return ParseCsr(compressedGraph, csrElement);
        }

        // Prefer "data" then "cssr" fields within compressedGraph
        string? encoded = null;
        if (compressedGraph.TryGetProperty("data", out var dataProp) && dataProp.ValueKind == JsonValueKind.String)
        {
            encoded = dataProp.GetString();
        }
        else if (compressedGraph.TryGetProperty("cssr", out var cssrProp) && cssrProp.ValueKind == JsonValueKind.String)
        {
            encoded = cssrProp.GetString();
        }

        if (string.IsNullOrWhiteSpace(encoded))
        {
            throw new InvalidOperationException("compressedGraph does not contain a base64-encoded payload (data/cssr).");
        }

        var scriptPath = WriteTempPython();
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = "python",
                Arguments = $"\"{scriptPath}\"",
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start python process.");
            await using (var stdin = proc.StandardInput)
            {
                stdin.Write(encoded);
            }

            var stdout = proc.StandardOutput.ReadToEnd();
            var stderr = proc.StandardError.ReadToEnd();
            proc.WaitForExit();

            if (proc.ExitCode != 0)
            {
                throw new InvalidOperationException($"Python lineage decode failed (exit {proc.ExitCode}): {stderr}");
            }

            if (string.IsNullOrWhiteSpace(stdout))
            {
                throw new InvalidOperationException("Python lineage decode returned empty output.");
            }

            var result = JsonSerializer.Deserialize<GraphLineageResult>(stdout);
            if (result == null)
                throw new InvalidOperationException("Failed to deserialize lineage result from python output.");

            return result;
        }
        finally
        {
            TryDelete(scriptPath);
        }
    }

    private GraphLineageResult ParseCsr(JsonElement compressedGraph, JsonElement csrElement)
    {
        // labels are under compressedGraph.metadata.labels
        var labels = new List<string>();
        if (compressedGraph.TryGetProperty("metadata", out var metadata) &&
            metadata.TryGetProperty("labels", out var labelArr) &&
            labelArr.ValueKind == JsonValueKind.Array)
        {
            labels = labelArr.EnumerateArray()
                .Select(l => l.GetString() ?? string.Empty)
                .ToList();
        }

        var rowPtr = ReadSparseMap(csrElement, "rowPtr");
        var colInd = ReadSparseMap(csrElement, "colInd");

        if (rowPtr.Count == 0 || colInd.Count == 0)
            throw new InvalidOperationException("csr rowPtr/colInd missing or empty.");

        var edges = new List<GraphLineageEdge>();
        var nodeCount = rowPtr.Count - 1;
        for (int node = 0; node < nodeCount; node++)
        {
            var start = rowPtr[node];
            var end = rowPtr[node + 1];
            for (int idx = start; idx < end && idx < colInd.Count; idx++)
            {
                var targetIdx = colInd[idx];
                var fromLabel = node < labels.Count ? labels[node] : node.ToString();
                var toLabel = targetIdx < labels.Count ? labels[targetIdx] : targetIdx.ToString();
                edges.Add(new GraphLineageEdge { From = fromLabel, To = toLabel });
            }
        }

        return new GraphLineageResult
        {
            Nodes = labels,
            Edges = edges
        };
    }

    private static List<int> ReadSparseMap(JsonElement parent, string property)
    {
        var list = new List<(int Index, int Value)>();
        if (parent.TryGetProperty(property, out var map) && map.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in map.EnumerateObject())
            {
                if (int.TryParse(prop.Name, out var idx))
                {
                    if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out var val))
                    {
                        list.Add((idx, val));
                    }
                }
            }
        }

        return list
            .OrderBy(p => p.Index)
            .Select(p => p.Value)
            .ToList();
    }

    private static string WriteTempPython()
    {
        var script = """
import sys, json, base64, gzip, io

data_b64 = sys.stdin.read().strip()
if not data_b64:
    sys.stderr.write("No input provided")
    sys.exit(1)

try:
    raw = base64.b64decode(data_b64)
except Exception as ex:
    sys.stderr.write(f"base64 decode failed: {ex}")
    sys.exit(1)

try:
    raw = gzip.decompress(raw)
except Exception:
    # not gzip, continue with raw
    pass

try:
    graph = json.loads(raw.decode("utf-8"))
except Exception as ex:
    sys.stderr.write(f"json decode failed: {ex}")
    sys.exit(1)

labels = graph.get("labels") or []
edges_raw = graph.get("edges") or graph.get("Edges") or graph.get("E") or []

edges = []
for e in edges_raw:
    if isinstance(e, (list, tuple)) and len(e) >= 2:
        src_idx, dst_idx = e[0], e[1]
        src = labels[src_idx] if isinstance(src_idx, int) and src_idx < len(labels) else str(src_idx)
        dst = labels[dst_idx] if isinstance(dst_idx, int) and dst_idx < len(labels) else str(dst_idx)
        edges.append({"from": src, "to": dst})
    elif isinstance(e, dict) and "from" in e and "to" in e:
        edges.append({"from": e["from"], "to": e["to"]})

nodes = labels if isinstance(labels, list) else []

json.dump({"nodes": nodes, "edges": edges}, sys.stdout)
""";

        var path = Path.Combine(Path.GetTempPath(), $"lineage_decode_{Guid.NewGuid():N}.py");
        File.WriteAllText(path, script, Encoding.UTF8);
        return path;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { /* ignore */ }
    }
}

public class GraphLineageResult
{
    public List<string> Nodes { get; set; } = new();
    public List<GraphLineageEdge> Edges { get; set; } = new();
}

public class GraphLineageEdge
{
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
}

