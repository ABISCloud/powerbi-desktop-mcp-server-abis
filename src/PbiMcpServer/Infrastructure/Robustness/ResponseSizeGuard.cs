using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Documentation;

namespace PbiMcpServer.Infrastructure.Robustness;

public sealed class GuardedToolResponse
{
    public required bool SavedToFile { get; init; }
    public object? Data { get; init; }
    public string? FilePath { get; init; }
    public int? FileSizeKB { get; init; }
    public Dictionary<string, object?>? Summary { get; init; }
    public Dictionary<string, object?>? Preview { get; init; }
    public required string Message { get; init; }
}

public static class ResponseSizeGuard
{
    public const int MaxResponseSizeBytes = 300 * 1024;
    public const int MaxPreviewSizeBytes = 10 * 1024;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task<GuardedToolResponse> GuardAsync(
        object? result,
        string toolName,
        string? workspaceId,
        string? graphId,
        FileLogger? logger,
        CancellationToken cancellationToken = default)
    {
        var serialized = JsonSerializer.Serialize(result, JsonOptions);
        var responseSizeBytes = Encoding.UTF8.GetByteCount(serialized);
        var responseSizeKB = Math.Max(1, (int)Math.Round(responseSizeBytes / 1024.0));

        if (responseSizeBytes <= MaxResponseSizeBytes)
        {
            return new GuardedToolResponse
            {
                SavedToFile = false,
                Data = result,
                Message = $"Response size: {responseSizeKB}KB"
            };
        }

        if (string.IsNullOrWhiteSpace(workspaceId))
        {
            // No ABIS workspace: nothing can take the file, so say what the user can do instead.
            throw new InvalidOperationException(
                $"The result of '{toolName}' is too large to return in one answer " +
                $"({responseSizeKB} KB, limit {MaxResponseSizeBytes / 1024} KB). " +
                "Ask for less at a time, for example one table, fewer rows or a narrower scope. " +
                "With ABIS Desktop running, a result of this size is saved to a file in the ABIS workspace instead " +
                "(https://abis-cloud.nl).");
        }

        if (logger != null)
        {
            await logger.LogWarningAsync(
                $"[ResponseSizeGuard] Tool '{toolName}' produced oversized response ({responseSizeKB}KB). Saving to metafile.",
                cancellationToken);
        }

        using var jsonDoc = JsonDocument.Parse(serialized);
        var summary = CalculateSummary(jsonDoc.RootElement);
        var preview = CalculatePreview(jsonDoc.RootElement);

        var outputService = new AutodocOutputDirectoryService();
        var outputDir = outputService.GetOrCreateWorkspaceDirectory(workspaceId);

        // Kept for API compatibility even though workspace-level storage is preferred.
        if (!string.IsNullOrWhiteSpace(graphId))
        {
            _ = graphId;
        }

        var outputFileName = GenerateFileName(toolName);
        var filePath = Path.Combine(outputDir, outputFileName);

        var fileContent = BuildFileContent(serialized, summary);
        await File.WriteAllTextAsync(filePath, fileContent, Encoding.UTF8, cancellationToken);

        var fileSizeBytes = Encoding.UTF8.GetByteCount(fileContent);
        var fileSizeKB = Math.Max(1, (int)Math.Round(fileSizeBytes / 1024.0));

        return new GuardedToolResponse
        {
            SavedToFile = true,
            Data = null,
            FilePath = filePath,
            FileSizeKB = fileSizeKB,
            Summary = summary,
            Preview = preview,
            Message = $"Response too large ({responseSizeKB}KB). Saved to file. Use abis_core_workspace_read_metafile to read."
        };
    }

    private static string GenerateFileName(string toolName)
    {
        var timestamp = DateTime.UtcNow.ToString("yyyy-MM-ddTHH-mm-ss");
        var safeToolName = toolName.Replace(" ", "_", StringComparison.Ordinal).ToLowerInvariant();
        return $"{safeToolName}-{timestamp}.json";
    }

    private static string BuildFileContent(string serialized, Dictionary<string, object?> summary)
    {
        var root = JsonNode.Parse(serialized);
        if (root is JsonObject obj)
        {
            obj["_summary"] = JsonSerializer.SerializeToNode(summary, JsonOptions);
            return obj.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        }

        return serialized;
    }

    private static Dictionary<string, object?> CalculateSummary(JsonElement root)
    {
        var summary = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        if (root.ValueKind == JsonValueKind.Array)
        {
            summary["count"] = root.GetArrayLength();
            if (root.GetArrayLength() > 0 && root[0].ValueKind == JsonValueKind.Object)
            {
                summary["sampleKeys"] = root[0]
                    .EnumerateObject()
                    .Select(p => p.Name)
                    .Take(10)
                    .ToArray();
            }

            return summary;
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            summary["type"] = root.ValueKind.ToString().ToLowerInvariant();
            return summary;
        }

        if (TryGetArray(root, "nodes", out var nodes))
        {
            summary["nodeCount"] = nodes.GetArrayLength();
            var nodeTypes = nodes
                .EnumerateArray()
                .Select(n => TryGetStringProperty(n, "type") ?? TryGetStringProperty(n, "node_type"))
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(50)
                .ToArray();
            summary["nodeTypes"] = nodeTypes;
        }

        if (TryGetArray(root, "edges", out var edges))
        {
            summary["edgeCount"] = edges.GetArrayLength();
            var edgeTypes = edges
                .EnumerateArray()
                .Select(e => TryGetStringProperty(e, "type") ?? TryGetStringProperty(e, "edge_type"))
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(50)
                .ToArray();
            summary["edgeTypes"] = edgeTypes;
        }

        if (TryGetArray(root, "rows", out var rows))
        {
            summary["rowCount"] = rows.GetArrayLength();
        }

        if (TryGetArray(root, "results", out var results))
        {
            summary["resultCount"] = results.GetArrayLength();
        }

        if (TryGetArray(root, "columns", out var columns))
        {
            summary["columnCount"] = columns.GetArrayLength();
        }

        if (TryGetArray(root, "expressions", out var expressions))
        {
            summary["expressionCount"] = expressions.GetArrayLength();
        }

        if (TryGetArray(root, "measures", out var measures))
        {
            summary["measureCount"] = measures.GetArrayLength();
        }

        if (root.TryGetProperty("total", out var total) && total.ValueKind == JsonValueKind.Number)
        {
            summary["total"] = total.GetInt32();
        }

        if (root.TryGetProperty("limit", out var limit) && limit.ValueKind == JsonValueKind.Number)
        {
            summary["limit"] = limit.GetInt32();
        }

        if (root.TryGetProperty("offset", out var offset) && offset.ValueKind == JsonValueKind.Number)
        {
            summary["offset"] = offset.GetInt32();
        }

        if (summary.Count == 0)
        {
            summary["keys"] = root.EnumerateObject().Select(p => p.Name).Take(15).ToArray();
        }

        return summary;
    }

    private static Dictionary<string, object?>? CalculatePreview(JsonElement root)
    {
        var preview = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        if (root.ValueKind == JsonValueKind.Array)
        {
            preview["items"] = root.EnumerateArray()
                .Take(3)
                .Select(ToObject)
                .ToArray();
        }
        else if (root.ValueKind == JsonValueKind.Object)
        {
            AddArrayPreview(root, preview, "nodes");
            AddArrayPreview(root, preview, "edges");
            AddArrayPreview(root, preview, "rows");
            AddArrayPreview(root, preview, "results");
            AddArrayPreview(root, preview, "measures");
            AddArrayPreview(root, preview, "expressions");
        }

        if (preview.Count == 0)
            return null;

        var previewJson = JsonSerializer.Serialize(preview, JsonOptions);
        if (Encoding.UTF8.GetByteCount(previewJson) <= MaxPreviewSizeBytes)
            return preview;

        var slim = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in preview)
        {
            if (value is object[] values && values.Length > 0)
                slim[key] = new[] { values[0] };
        }

        var slimJson = JsonSerializer.Serialize(slim, JsonOptions);
        if (Encoding.UTF8.GetByteCount(slimJson) <= MaxPreviewSizeBytes)
            return slim;

        return new Dictionary<string, object?> { ["note"] = "Preview omitted due to size" };
    }

    private static void AddArrayPreview(JsonElement root, IDictionary<string, object?> target, string propertyName)
    {
        if (!TryGetArray(root, propertyName, out var arrayElement))
            return;

        target[propertyName] = arrayElement
            .EnumerateArray()
            .Take(3)
            .Select(ToObject)
            .ToArray();
    }

    private static bool TryGetArray(JsonElement root, string propertyName, out JsonElement value)
    {
        if (root.TryGetProperty(propertyName, out value) && value.ValueKind == JsonValueKind.Array)
            return true;

        value = default;
        return false;
    }

    private static string? TryGetStringProperty(JsonElement obj, string propertyName)
    {
        if (obj.ValueKind != JsonValueKind.Object)
            return null;

        return obj.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static object? ToObject(JsonElement element)
    {
        return JsonSerializer.Deserialize<object?>(element.GetRawText(), JsonOptions);
    }
}
