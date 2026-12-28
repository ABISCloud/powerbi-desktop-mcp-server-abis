using System.Text.Json;
using PbiMcpServer.Capabilities.Graph;
using PbiMcpServer.Services.Crystal;

namespace PbiMcpServer.Capabilities.Crystal;

public sealed class CrystalInspect : IMcpCapability
{
    private readonly CrystalSidecarClient _client;

    public CrystalInspect(CrystalSidecarClient client)
    {
        _client = client;
    }

    public string Name => "crystal.inspect";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var payload = GraphInfer.RequireObject(parameters, "crystal.inspect requires an object payload.");
        var filePath = GraphInfer.ReadString(payload, "filePath");
        if (string.IsNullOrWhiteSpace(filePath))
            throw new InvalidOperationException("crystal.inspect requires 'filePath'.");

        var inspect = await _client.InspectAsync(filePath, cancellationToken);
        return inspect;
    }
}
