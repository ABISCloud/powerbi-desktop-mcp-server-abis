namespace PbiMcpServer.Models.BestPractices;

public class BestPracticesTokenUsage
{
    public string AnalysisId { get; set; } = string.Empty;
    public string ClientId { get; set; } = "unknown";
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public int InputTokens { get; set; }
    public int OutputTokens { get; set; }
    public int TotalTokens => InputTokens + OutputTokens;
    public string AnalysisType { get; set; } = string.Empty;
    public decimal EstimatedCost { get; set; }
}
