using System.Text.Json.Serialization;

namespace PbiMcpServer.Models.BestPractices;

/// <summary>
/// Represents a single Microsoft Best Practice Analyzer rule for DAX/model validation.
/// Loaded from assets/officialdocs/BestPracticesDaxBpaRules.json.
/// </summary>
public class DaxBpaRule
{
    [JsonPropertyName("ID")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("Name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("Category")]
    public string Category { get; set; } = string.Empty;

    [JsonPropertyName("Description")]
    public string Description { get; set; } = string.Empty;

    [JsonPropertyName("Severity")]
    public int Severity { get; set; }

    [JsonPropertyName("Scope")]
    public string Scope { get; set; } = string.Empty;

    [JsonPropertyName("Expression")]
    public string Expression { get; set; } = string.Empty;

    [JsonPropertyName("FixExpression")]
    public string? FixExpression { get; set; }

    [JsonPropertyName("CompatibilityLevel")]
    public int CompatibilityLevel { get; set; }
}
