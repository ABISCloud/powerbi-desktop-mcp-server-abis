using System.Linq;
using PbiMcpServer.Models.BestPractices;
using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Services.BestPractices;

public interface IBestPracticesAnalysisService
{
    Task<BestPracticesAnalysisResult> AnalyzeAsync(
        string tableName,
        string? powerQueryCode,
        bool includePowerQueryAnalysis,
        bool includeDaxRules,
        bool enableAi,
        string? clientId,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Coordinates DAX BPA rules loading, context-aware M code analysis, and AI analysis.
/// </summary>
public class BestPracticesAnalysisService : IBestPracticesAnalysisService
{
    private readonly IDaxBpaRulesService _daxRulesService;
    private readonly ITableTypeDetector _tableTypeDetector;
    private readonly IMCodeContextAnalyzer _mCodeContextAnalyzer;
    private readonly IAiBestPracticesAnalyzer _aiAnalyzer;

    public BestPracticesAnalysisService(
        IDaxBpaRulesService daxRulesService,
        ITableTypeDetector tableTypeDetector,
        IMCodeContextAnalyzer mCodeContextAnalyzer,
        IAiBestPracticesAnalyzer aiAnalyzer)
    {
        _daxRulesService = daxRulesService ?? throw new ArgumentNullException(nameof(daxRulesService));
        _tableTypeDetector = tableTypeDetector ?? throw new ArgumentNullException(nameof(tableTypeDetector));
        _mCodeContextAnalyzer = mCodeContextAnalyzer ?? throw new ArgumentNullException(nameof(mCodeContextAnalyzer));
        _aiAnalyzer = aiAnalyzer ?? throw new ArgumentNullException(nameof(aiAnalyzer));
    }

    public async Task<BestPracticesAnalysisResult> AnalyzeAsync(
        string tableName,
        string? powerQueryCode,
        bool includePowerQueryAnalysis,
        bool includeDaxRules,
        bool enableAi,
        string? clientId,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);

        var detection = _tableTypeDetector.Detect(tableName, powerQueryCode);
        var result = new BestPracticesAnalysisResult
        {
            TableName = tableName,
            TableTypeDetection = detection
        };

        if (includePowerQueryAnalysis)
        {
            var contextIssues = await _mCodeContextAnalyzer.AnalyzeAsync(
                tableName,
                powerQueryCode,
                detection,
                cancellationToken).ConfigureAwait(false);

            result.PowerQueryIssues.AddRange(contextIssues);

            if (enableAi)
            {
                var aiResult = await _aiAnalyzer.AnalyzePowerQueryAsync(
                    tableName,
                    powerQueryCode,
                    detection,
                    clientId,
                    cancellationToken).ConfigureAwait(false);

                if (aiResult.Issues.Any())
                {
                    result.PowerQueryIssues.AddRange(aiResult.Issues);
                }

                result.AiSummary = aiResult.Summary;
                result.TokenUsage = aiResult.TokenUsage;
            }
        }

        if (includeDaxRules)
        {
            result.DaxRules = await _daxRulesService.GetRulesAsync(cancellationToken).ConfigureAwait(false);
        }

        return result;
    }
}
