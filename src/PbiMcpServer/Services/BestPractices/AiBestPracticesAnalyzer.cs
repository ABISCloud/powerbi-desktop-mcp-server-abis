using PbiMcpServer.Models.BestPractices;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.AI;

namespace PbiMcpServer.Services.BestPractices;

public interface IAiBestPracticesAnalyzer
{
    Task<AiBestPracticesResult> AnalyzePowerQueryAsync(
        string tableName,
        string? mCode,
        TableTypeDetectionResult detection,
        string? clientId,
        CancellationToken cancellationToken = default);
}

public class AiBestPracticesResult
{
    public IReadOnlyList<MCodeIssue> Issues { get; set; } = Array.Empty<MCodeIssue>();
    public BestPracticesTokenUsage? TokenUsage { get; set; }
    public string? Summary { get; set; }
}

/// <summary>
/// Uses Claude to provide AI-powered assessment of Power Query M code and logs token usage.
/// </summary>
public class AiBestPracticesAnalyzer : IAiBestPracticesAnalyzer
{
    private readonly IClaudeSamplingService _claude;
    private readonly IBestPracticesTokenAggregator _tokenAggregator;

    public AiBestPracticesAnalyzer(IClaudeSamplingService claude, IBestPracticesTokenAggregator tokenAggregator)
    {
        _claude = claude ?? throw new ArgumentNullException(nameof(claude));
        _tokenAggregator = tokenAggregator ?? throw new ArgumentNullException(nameof(tokenAggregator));
    }

    public async Task<AiBestPracticesResult> AnalyzePowerQueryAsync(
        string tableName,
        string? mCode,
        TableTypeDetectionResult detection,
        string? clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        ArgumentNullException.ThrowIfNull(detection);

        if (string.IsNullOrWhiteSpace(mCode))
        {
            return new AiBestPracticesResult();
        }

        var systemPrompt =
            "You are a Power Query and DAX best practices reviewer. " +
            "Provide concise, actionable feedback. Do not suggest generic fixes when the pattern is appropriate for the detected table type. " +
            "Return a short summary only.";

        var userPrompt =
            $"Table: {tableName}\n" +
            $"DetectedType: {detection.TableType}\n" +
            $"Reasons: {string.Join("; ", detection.Reasons)}\n" +
            "M Code:\n" +
            mCode;

        var response = await _claude.RequestAnalysisAsync(systemPrompt, userPrompt, cancellationToken: cancellationToken).ConfigureAwait(false);

        var tokenTracker = TokenUsageTracker.EstimateFromContent(systemPrompt.Length + userPrompt.Length, response.Length);
        var tokenUsage = new BestPracticesTokenUsage
        {
            AnalysisId = Guid.NewGuid().ToString("N"),
            ClientId = clientId ?? "unknown",
            Timestamp = DateTime.UtcNow,
            InputTokens = tokenTracker.InputTokens,
            OutputTokens = tokenTracker.OutputTokens,
            AnalysisType = "powerquery_ai",
            EstimatedCost = 0m // Pricing not provided; keep zero to avoid inaccurate billing.
        };

        await _tokenAggregator.RecordAsync(tokenUsage, cancellationToken).ConfigureAwait(false);

        var issues = new List<MCodeIssue>
        {
            new()
            {
                Severity = "Info",
                Issue = $"AI: {response.Trim()}"
            }
        };

        return new AiBestPracticesResult
        {
            Issues = issues,
            TokenUsage = tokenUsage,
            Summary = response.Trim()
        };
    }
}
