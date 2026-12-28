using System.Text;
using System.Text.Json;
using PbiMcpServer.Services.AI;
using PbiMcpServer.Services.Graph;

namespace PbiMcpServer.Capabilities.Graph;

public sealed class GraphInferHints : IModelIndependentCapability
{
    private readonly JsonTreeWalker _walker;
    private readonly IMcpSamplingClient _samplingClient;

    public GraphInferHints(JsonTreeWalker walker, IMcpSamplingClient samplingClient)
    {
        _walker = walker;
        _samplingClient = samplingClient;
    }

    public string Name => "graph.inferHints";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var payload = GraphInfer.RequireObject(parameters, "graph.inferHints requires an object payload.");
        var schemaName = GraphInfer.ReadString(payload, "schemaName") ?? "custom-json-v1";
        var sampleRoot = ReadSampleJson(payload);

        var (nodesById, _, _) = _walker.Build(sampleRoot, rootIdentity: "sample-json");
        var catalog = BuildStructuralCatalog(nodesById.Values);

        var systemPrompt = """
            You are generating a strict JSON hint file for graph lineage extraction.
            Return only valid JSON matching this shape:
            {
              "schemaName": "...",
              "nodeIdentityField": "...",
              "typeDiscriminators": ["..."],
              "externalIdentity": { "TypeName": "{Template}" },
              "expressionFields": [
                {
                  "path": "$....",
                  "tokens": [{ "regex": "...", "resolves": "...", "edge": "..." }],
                  "foreignKey": { "targetPath": "$....", "edge": "..." }
                }
              ]
            }
            Never include markdown fences.
            """;

        var userPrompt = $$"""
            Target schemaName: {{schemaName}}

            Sample structural catalog:
            {{catalog}}

            Infer:
            1) best nodeIdentityField
            2) any typeDiscriminators
            3) externalIdentity templates for the most useful types
            4) expressionFields with token regexes and foreign-key links

            Return only the JSON object.
            """;

        var response = await _samplingClient.SendSamplingRequestAsync(systemPrompt, userPrompt, maxTokens: 4096, timeoutSeconds: 30, cancellationToken: cancellationToken);
        var text = ExtractText(response);
        var rawJson = ExtractJsonObject(text);

        HintFile? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<HintFile>(rawJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"graph.inferHints AI response could not be parsed as JSON: {ex.Message}");
        }

        if (parsed is null)
            throw new InvalidOperationException("graph.inferHints AI response produced empty JSON.");

        return new
        {
            schemaName,
            hint = parsed,
            raw = rawJson
        };
    }

    private static JsonElement ReadSampleJson(JsonElement payload)
    {
        if (payload.TryGetProperty("sampleJson", out var sampleJson))
        {
            if (sampleJson.ValueKind == JsonValueKind.String)
            {
                using var doc = JsonDocument.Parse(sampleJson.GetString() ?? throw new InvalidOperationException("sampleJson cannot be null."));
                return doc.RootElement.Clone();
            }

            return sampleJson.Clone();
        }

        return GraphInfer.ReadJsonDocument(payload);
    }

    private static string BuildStructuralCatalog(IEnumerable<GraphNodeWorkItem> nodes)
    {
        var groups = nodes
            .GroupBy(n => n.Type, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase);

        var builder = new StringBuilder();
        foreach (var group in groups)
        {
            builder.AppendLine($"Type: {group.Key}");
            var sample = group.Take(3).ToArray();
            foreach (var node in sample)
            {
                var props = string.Join(", ", node.Properties
                    .OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(p => $"{p.Key}={p.Value}"));
                builder.AppendLine($"  - name={node.Name}; path={node.SourcePath}; props=[{props}]");
            }
        }

        return builder.ToString();
    }

    private static string ExtractText(JsonElement response)
    {
        if (response.TryGetProperty("message", out var message)
            && message.TryGetProperty("content", out var content)
            && content.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in content.EnumerateArray())
            {
                if (item.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String)
                    return text.GetString() ?? string.Empty;
            }
        }

        return response.GetRawText();
    }

    private static string ExtractJsonObject(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start)
            throw new InvalidOperationException("graph.inferHints AI response did not contain a JSON object.");
        return text[start..(end + 1)];
    }
}
