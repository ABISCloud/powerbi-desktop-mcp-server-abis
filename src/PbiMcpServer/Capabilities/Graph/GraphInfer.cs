using System.Text.Json;
using PbiMcpServer.Services.Graph;

namespace PbiMcpServer.Capabilities.Graph;

public sealed class GraphInfer : IModelIndependentCapability
{
    private readonly GraphInferenceService _inferenceService;
    private readonly GraphHintCatalog _hintCatalog;

    public GraphInfer(GraphInferenceService inferenceService, GraphHintCatalog hintCatalog)
    {
        _inferenceService = inferenceService;
        _hintCatalog = hintCatalog;
    }

    public string Name => "graph.infer";

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var payload = RequireObject(parameters, "graph.infer requires an object payload.");
        var root = ReadJsonDocument(payload);
        var rootIdentity = ReadString(payload, "rootIdentity")
            ?? ReadString(payload, "filePath")
            ?? "inline-json";

        var hints = ResolveHints(payload);
        var result = _inferenceService.Infer(root, rootIdentity, hints);
        return Task.FromResult<object?>(result);
    }

    private HintFile? ResolveHints(JsonElement payload)
    {
        if (payload.TryGetProperty("hints", out var inlineHints))
            return _hintCatalog.ParseInline(inlineHints);
        var hintName = ReadString(payload, "hintsName");
        return string.IsNullOrWhiteSpace(hintName) ? null : _hintCatalog.LoadByName(hintName);
    }

    internal static JsonElement RequireObject(JsonElement? parameters, string message)
    {
        if (!parameters.HasValue || parameters.Value.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException(message);
        return parameters.Value;
    }

    internal static string? ReadString(JsonElement payload, string key)
    {
        if (!payload.TryGetProperty(key, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;
        return prop.GetString();
    }

    internal static int ReadInt(JsonElement payload, string key, int defaultValue)
    {
        if (!payload.TryGetProperty(key, out var prop) || prop.ValueKind != JsonValueKind.Number || !prop.TryGetInt32(out var value))
            return defaultValue;
        return value;
    }

    internal static JsonElement ReadJsonDocument(JsonElement payload)
    {
        if (payload.TryGetProperty("json", out var jsonProp))
        {
            if (jsonProp.ValueKind == JsonValueKind.String)
            {
                using var doc = JsonDocument.Parse(jsonProp.GetString() ?? throw new InvalidOperationException("json cannot be null."));
                return doc.RootElement.Clone();
            }

            return jsonProp.Clone();
        }

        if (payload.TryGetProperty("document", out var documentProp))
            return documentProp.Clone();

        throw new InvalidOperationException("graph.infer requires either 'json' or 'document'.");
    }
}
