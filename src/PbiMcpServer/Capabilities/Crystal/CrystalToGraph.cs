using System.Text.Json;
using PbiMcpServer.Capabilities.Graph;
using PbiMcpServer.Services.Crystal;
using PbiMcpServer.Services.Graph;

namespace PbiMcpServer.Capabilities.Crystal;

public sealed class CrystalToGraph : IMcpCapability
{
    private readonly CrystalSidecarClient _client;
    private readonly GraphInferenceService _inferenceService;
    private readonly GraphHintCatalog _hintCatalog;

    public CrystalToGraph(
        CrystalSidecarClient client,
        GraphInferenceService inferenceService,
        GraphHintCatalog hintCatalog)
    {
        _client = client;
        _inferenceService = inferenceService;
        _hintCatalog = hintCatalog;
    }

    public string Name => "crystal.toGraph";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var payload = GraphInfer.RequireObject(parameters, "crystal.toGraph requires an object payload.");
        var filePath = GraphInfer.ReadString(payload, "filePath");
        if (string.IsNullOrWhiteSpace(filePath))
            throw new InvalidOperationException("crystal.toGraph requires 'filePath'.");

        var inspectJson = await _client.InspectAsync(filePath, cancellationToken);
        var hints = _hintCatalog.LoadByName("crystal-rpt-v1");
        var fullGraph = _inferenceService.Infer(inspectJson, filePath, hints);

        var lineageNodeId = GraphInfer.ReadString(payload, "lineageNodeId");
        if (string.IsNullOrWhiteSpace(lineageNodeId))
            return fullGraph;

        var depth = GraphInfer.ReadInt(payload, "depth", 3);
        var direction = GraphInfer.ReadString(payload, "direction") ?? "both";
        if (!direction.Equals("both", StringComparison.OrdinalIgnoreCase)
            && !direction.Equals("upstream", StringComparison.OrdinalIgnoreCase)
            && !direction.Equals("downstream", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("direction must be one of: both, upstream, downstream.");
        }

        return _inferenceService.QueryLineage(fullGraph, lineageNodeId, depth, direction);
    }
}
