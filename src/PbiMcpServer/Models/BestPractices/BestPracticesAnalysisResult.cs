using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Models.BestPractices;

public class BestPracticesAnalysisResult
{
    public string TableName { get; set; } = string.Empty;
    public TableTypeDetectionResult TableTypeDetection { get; set; } = new();

    public List<MCodeIssue> PowerQueryIssues { get; set; } = new();
    public string? AiSummary { get; set; }
    public BestPracticesTokenUsage? TokenUsage { get; set; }

    /// <summary>
    /// Loaded Microsoft BPA rules (metadata only). Evaluation is not performed here.
    /// </summary>
    public IReadOnlyList<DaxBpaRule> DaxRules { get; set; } = Array.Empty<DaxBpaRule>();
}
