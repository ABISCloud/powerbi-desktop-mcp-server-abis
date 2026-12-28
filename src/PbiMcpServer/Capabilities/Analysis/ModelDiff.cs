using System.Text;
using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Documentation;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Analysis;

public class ModelDiff : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly ModelBimSerializationService _bimSerializer;
    private readonly CurrentWorkspaceService? _currentWorkspaceService;
    private readonly AutodocOutputDirectoryService _autodocOutputDirectoryService;
    private readonly FileLogger? _logger;

    public string Name => "model.diff";

    public ModelDiff(
        IModelOperations modelOperations,
        ModelBimSerializationService bimSerializer,
        CurrentWorkspaceService? currentWorkspaceService,
        AutodocOutputDirectoryService autodocOutputDirectoryService,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _bimSerializer = bimSerializer;
        _currentWorkspaceService = currentWorkspaceService;
        _autodocOutputDirectoryService = autodocOutputDirectoryService;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var snapshot1 = parameters?.TryGetProperty("snapshot1", out var snapshot1Element) == true ? snapshot1Element.GetString() : null;
        var snapshot2 = parameters?.TryGetProperty("snapshot2", out var snapshot2Element) == true ? snapshot2Element.GetString() : "current";

        if (string.IsNullOrWhiteSpace(snapshot1))
        {
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();
            var json = await _bimSerializer.SerializeModelToAbisBimAsync(model, cancellationToken);
            var path = await ResolveSnapshotPathAsync(cancellationToken);
            await File.WriteAllTextAsync(path, json.RootElement.GetRawText(), Encoding.UTF8, cancellationToken);
            return new
            {
                success = true,
                snapshot1 = path,
                message = "Created baseline snapshot. Call model_diff again with snapshot1 to compare."
            };
        }

        var left = await LoadSnapshotAsync(snapshot1, cancellationToken);
        JsonDocument right;
        if (string.Equals(snapshot2, "current", StringComparison.OrdinalIgnoreCase))
        {
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();
            right = await _bimSerializer.SerializeModelToAbisBimAsync(model, cancellationToken);
        }
        else
        {
            right = await LoadSnapshotAsync(snapshot2, cancellationToken);
        }

        var leftModel = left.RootElement.GetProperty("model");
        var rightModel = right.RootElement.GetProperty("model");

        var leftTables = ReadNames(leftModel, "tables");
        var rightTables = ReadNames(rightModel, "tables");
        var leftRelationships = ReadNames(leftModel, "relationships");
        var rightRelationships = ReadNames(rightModel, "relationships");
        var leftMeasures = ReadNestedNames(leftModel, "tables", "measures");
        var rightMeasures = ReadNestedNames(rightModel, "tables", "measures");
        var leftColumns = ReadNestedNames(leftModel, "tables", "columns");
        var rightColumns = ReadNestedNames(rightModel, "tables", "columns");

        object result = new
        {
            success = true,
            snapshot1,
            snapshot2 = string.Equals(snapshot2, "current", StringComparison.OrdinalIgnoreCase) ? "current" : snapshot2,
            tables = BuildDiff(leftTables, rightTables),
            columns = BuildDiff(leftColumns, rightColumns),
            measures = BuildDiff(leftMeasures, rightMeasures),
            relationships = BuildDiff(leftRelationships, rightRelationships)
        };

        return result;
    }

    private async Task<string> ResolveSnapshotPathAsync(CancellationToken cancellationToken)
    {
        if (_currentWorkspaceService == null)
        {
            throw new InvalidOperationException(
                "model_diff snapshot storage requires ABIS workspace context, but ABIS bridge is not available.");
        }

        var workspaceContext = await _currentWorkspaceService.GetFullContextAsync(cancellationToken);
        var workspaceDirectory = _autodocOutputDirectoryService.GetOrCreateWorkspaceDirectory(workspaceContext.WorkspaceId);
        return Path.Combine(workspaceDirectory, $"snapshot-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
    }

    private static async Task<JsonDocument> LoadSnapshotAsync(string? path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("snapshot path is required");
        if (!File.Exists(path))
            throw new InvalidOperationException($"Snapshot file not found: {path}");

        var text = await File.ReadAllTextAsync(path, cancellationToken);
        return JsonDocument.Parse(text);
    }

    private static HashSet<string> ReadNames(JsonElement root, string propertyName)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!root.TryGetProperty(propertyName, out var items) || items.ValueKind != JsonValueKind.Array)
            return set;

        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("name", out var nameElement))
            {
                var name = nameElement.GetString();
                if (!string.IsNullOrWhiteSpace(name))
                    set.Add(name);
            }
        }

        return set;
    }

    private static HashSet<string> ReadNestedNames(JsonElement root, string containerProperty, string nestedProperty)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!root.TryGetProperty(containerProperty, out var containers) || containers.ValueKind != JsonValueKind.Array)
            return set;

        foreach (var container in containers.EnumerateArray())
        {
            var containerName = container.TryGetProperty("name", out var containerNameElement) ? containerNameElement.GetString() : null;
            if (!container.TryGetProperty(nestedProperty, out var nestedItems) || nestedItems.ValueKind != JsonValueKind.Array)
                continue;

            foreach (var item in nestedItems.EnumerateArray())
            {
                if (item.TryGetProperty("name", out var nameElement))
                {
                    var name = nameElement.GetString();
                    if (!string.IsNullOrWhiteSpace(name))
                        set.Add($"{containerName}.{name}");
                }
            }
        }

        return set;
    }

    private static object BuildDiff(HashSet<string> left, HashSet<string> right)
    {
        var added = right.Except(left, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        var removed = left.Except(right, StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
        return new
        {
            added,
            removed,
            modified = Array.Empty<string>()
        };
    }
}
