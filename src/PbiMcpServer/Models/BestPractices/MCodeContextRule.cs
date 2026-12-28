using System.Text.Json.Serialization;

namespace PbiMcpServer.Models.BestPractices;

public class MCodeContextRuleSet
{
    [JsonPropertyName("version")]
    public string Version { get; set; } = "1.0.0";

    [JsonPropertyName("rules")]
    public List<MCodeContextRule> Rules { get; set; } = new();
}

public class MCodeContextRule
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("tableTypes")]
    public List<string> TableTypes { get; set; } = new();

    [JsonPropertyName("severity")]
    public string Severity { get; set; } = "Info";

    [JsonPropertyName("message")]
    public string Message { get; set; } = string.Empty;

    /// <summary>
    /// Optional set of substrings that must be present to consider this rule applicable.
    /// </summary>
    [JsonPropertyName("matchAny")]
    public List<string>? MatchAny { get; set; }

    /// <summary>
    /// If provided, at least one must be present; otherwise the rule will emit an issue.
    /// </summary>
    [JsonPropertyName("mustContainAny")]
    public List<string>? MustContainAny { get; set; }

    /// <summary>
    /// If true, rule is skipped when M code is absent.
    /// </summary>
    [JsonPropertyName("requireContext")]
    public bool RequireContext { get; set; }
}
