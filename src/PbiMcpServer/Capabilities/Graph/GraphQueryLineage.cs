using System.Text.Json;
using PbiMcpServer.Services.Graph;

namespace PbiMcpServer.Capabilities.Graph;

public sealed class GraphQueryLineage : IModelIndependentCapability
{
    private readonly GraphInferenceService _inferenceService;
    private readonly GraphHintCatalog _hintCatalog;

    public GraphQueryLineage(GraphInferenceService inferenceService, GraphHintCatalog hintCatalog)
    {
        _inferenceService = inferenceService;
        _hintCatalog = hintCatalog;
    }

    public string Name => "graph.queryLineage";

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var payload = GraphInfer.RequireObject(parameters, "graph.queryLineage requires an object payload.");
        var lineageId = GraphInfer.ReadString(payload, "lineageId");
        if (string.IsNullOrWhiteSpace(lineageId))
            throw new InvalidOperationException("graph.queryLineage requires 'lineageId'.");

        var root = GraphInfer.ReadJsonDocument(payload);
        var rootIdentity = GraphInfer.ReadString(payload, "rootIdentity")
            ?? GraphInfer.ReadString(payload, "filePath")
            ?? "inline-json";

        var hints = ResolveHints(payload);
        var fullGraph = _inferenceService.Infer(root, rootIdentity, hints);

        var depth = GraphInfer.ReadInt(payload, "depth", 3);
        var direction = GraphInfer.ReadString(payload, "direction") ?? "both";
        if (!direction.Equals("both", StringComparison.OrdinalIgnoreCase)
            && !direction.Equals("upstream", StringComparison.OrdinalIgnoreCase)
            && !direction.Equals("downstream", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("direction must be one of: both, upstream, downstream.");
        }

        var result = _inferenceService.QueryLineage(fullGraph, lineageId, depth, direction);
        return Task.FromResult<object?>(result);
    }

    private HintFile? ResolveHints(JsonElement payload)
    {
        if (payload.TryGetProperty("hints", out var inlineHints))
            return _hintCatalog.ParseInline(inlineHints);
        var hintName = GraphInfer.ReadString(payload, "hintsName");
        return string.IsNullOrWhiteSpace(hintName) ? null : _hintCatalog.LoadByName(hintName);
    }
}
