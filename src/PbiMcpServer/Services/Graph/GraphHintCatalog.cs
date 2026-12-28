using System.Text.Json;

namespace PbiMcpServer.Services.Graph;

public sealed class GraphHintCatalog
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public HintFile LoadByName(string hintName)
    {
        if (string.IsNullOrWhiteSpace(hintName))
            throw new InvalidOperationException("hintsName is required.");

        var fileName = hintName.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
            ? hintName
            : $"{hintName}.json";

        var candidatePaths = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "Assets", "Graph", "Hints", fileName),
            Path.Combine(AppContext.BaseDirectory, "src", "PbiMcpServer", "Assets", "Graph", "Hints", fileName)
        };

        var path = candidatePaths.FirstOrDefault(File.Exists) ?? FindByWalkingUp(fileName);
        if (path is null)
            throw new InvalidOperationException($"Hint file '{hintName}' was not found.");

        var json = File.ReadAllText(path);
        var hint = JsonSerializer.Deserialize<HintFile>(json, JsonOptions);
        if (hint is null)
            throw new InvalidOperationException($"Hint file '{hintName}' could not be parsed.");
        return hint;
    }

    public HintFile ParseInline(JsonElement hintsElement)
    {
        var hint = JsonSerializer.Deserialize<HintFile>(hintsElement.GetRawText(), JsonOptions);
        if (hint is null)
            throw new InvalidOperationException("Inline hints payload could not be parsed.");
        return hint;
    }

    private static string? FindByWalkingUp(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "PbiMcpServer", "Assets", "Graph", "Hints", fileName);
            if (File.Exists(candidate))
                return candidate;
            dir = dir.Parent;
        }

        return null;
    }
}
