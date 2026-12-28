namespace PbiMcpServer.Mcp;

/// <summary>
/// Normalizes tool names to canonical internal format: "model.measureUpdate"
/// </summary>
public class ToolNameNormalizer
{
    /// <summary>
    /// Normalizes tool name to canonical format: "model.{objectType}{action}"
    /// Handles: "model_measure_update", "model.measureUpdate", "model.measure_update", "measureUpdate"
    /// Non-model tools (e.g., "listTables") are passed through unchanged
    /// </summary>
    public string NormalizeToCanonical(string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName))
            throw new ArgumentException("Tool name cannot be null or empty", nameof(toolName));

        // CRITICAL: Detect non-model tools and pass through unchanged
        // Non-model tools don't start with "model" and aren't model write operations
        // Examples: "listTables", "getMeasure", "listMeasures"
        if (!toolName.StartsWith("model", StringComparison.OrdinalIgnoreCase) &&
            !toolName.Contains("measure", StringComparison.OrdinalIgnoreCase) &&
            !toolName.Contains("table", StringComparison.OrdinalIgnoreCase) &&
            !toolName.Contains("column", StringComparison.OrdinalIgnoreCase) &&
            !toolName.Contains("relationship", StringComparison.OrdinalIgnoreCase))
        {
            // Non-model tool - return as-is
            return toolName;
        }

        // Tokenize: split on both underscores and dots
        var parts = toolName.Split(new[] { '_', '.' }, StringSplitOptions.RemoveEmptyEntries);
        
        if (parts.Length == 0)
            throw new ArgumentException($"Invalid tool name format: {toolName}", nameof(toolName));

        // Detect if "model" prefix exists
        var startIndex = 0;
        if (parts[0].Equals("model", StringComparison.OrdinalIgnoreCase))
        {
            startIndex = 1;
        }

        if (parts.Length <= startIndex)
            throw new ArgumentException($"Tool name must include object type and action: {toolName}", nameof(toolName));

        // Rebuild canonical form: "model.{objectType}{action}"
        // Example: ["model", "measure", "update"] -> "model.measureUpdate"
        // Example: ["measure", "update"] -> "model.measureUpdate"
        var objectType = parts[startIndex];
        var action = startIndex + 1 < parts.Length ? parts[startIndex + 1] : "unknown";
        
        // Convert action to camelCase (capitalize first letter)
        action = char.ToUpperInvariant(action[0]) + action.Substring(1).ToLowerInvariant();
        
        return $"model.{objectType}{action}";
    }
}

