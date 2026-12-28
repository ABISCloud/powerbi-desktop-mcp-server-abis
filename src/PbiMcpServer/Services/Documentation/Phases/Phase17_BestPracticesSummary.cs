using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 17: Best Practices Summary
/// Runs a lightweight BPA check on the first table to surface rule issues for documentation.
/// </summary>
public class Phase17_BestPracticesSummary : IAnalysisPhase
{
    private readonly BestPracticesAnalysisService _bpaService;
    private readonly TomMetadataProvider _metadataProvider;
    private readonly ILogger<Phase17_BestPracticesSummary>? _logger;

    public Phase17_BestPracticesSummary(
        BestPracticesAnalysisService bpaService,
        TomMetadataProvider metadataProvider,
        ILogger<Phase17_BestPracticesSummary>? logger = null)
    {
        _bpaService = bpaService ?? throw new ArgumentNullException(nameof(bpaService));
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));
        _logger = logger;
    }

    public string PhaseName => "Best Practices Summary";
    public int PhaseNumber => 17;

    public async Task<PhaseResult> ExecuteAsync(AnalysisContext context, CancellationToken cancellationToken = default)
    {
        var result = new PhaseResult
        {
            PhaseName = PhaseName,
            PhaseNumber = PhaseNumber
        };

        try
        {
            _logger?.LogInformation("Phase 17: Best Practices Summary started");

            var tables = context.Model?.Tables?.Cast<Table>().ToList();
            if (tables == null || tables.Count == 0)
            {
                context.SetData("bpaSummary", new BpaSummary { Notes = "No tables available for BPA analysis." });
                result.Success = true;
                return result;
            }

            var firstTable = tables.First().Name;
            var analysis = await _bpaService.AnalyzeAsync(
                tableName: firstTable,
                powerQueryCode: null,
                includePowerQueryAnalysis: false,
                includeDaxRules: true,
                enableAi: false,
                clientId: null,
                cancellationToken: cancellationToken);

            var issueCount = analysis?.PowerQueryIssues?.Count ?? 0;
            var summary = new BpaSummary
            {
                TablesAnalyzed = 1,
                IssuesFound = issueCount,
                Severity = issueCount > 0 ? "Medium" : "Info",
                Notes = issueCount > 0
                    ? "Best practice issues detected in sampled table. Run analyze_best_practices for full coverage."
                    : "No best practice issues detected in sampled table."
            };

            context.SetData("bpaSummary", summary);

            result.Success = true;
            result.Data = summary;

            _logger?.LogInformation("Phase 17 complete: Issues={Issues}", summary.IssuesFound);
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Phase 17 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }
}

