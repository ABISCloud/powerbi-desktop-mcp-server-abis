using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Services.AI;
using System.Text.Json;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 10: Data Quality Analysis
/// Analyzes data quality metrics and identifies issues
/// Runs after Document Generation (Phase 9) as it's not required for markdown generation
/// </summary>
public class Phase10_DataQualityAnalysis : IAnalysisPhase
{
    private readonly IClaudeSamplingService _ai;
    private readonly ILogger<Phase10_DataQualityAnalysis>? _logger;

    public string PhaseName => "Data Quality Analysis";
    public int PhaseNumber => 10;

    public Phase10_DataQualityAnalysis(IClaudeSamplingService ai, ILogger<Phase10_DataQualityAnalysis>? logger = null)
    {
        _ai = ai;
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(
        AnalysisContext context,
        CancellationToken cancellationToken = default)
    {
        var result = new PhaseResult
        {
            PhaseName = PhaseName,
            PhaseNumber = PhaseNumber
        };

        try
        {
            _logger?.LogInformation("Phase 10: Data Quality Analysis started");

            var tables = context.Model.Tables.Cast<Table>().ToList();
            var qualityMetrics = new
            {
                TablesWithDescriptions = tables.Count(t => !string.IsNullOrWhiteSpace(t.Description)),
                TablesWithoutDescriptions = tables.Count(t => string.IsNullOrWhiteSpace(t.Description)),
                TotalColumns = tables.Sum(t => t.Columns.Count),
                ColumnsWithDescriptions = tables.Sum(t => t.Columns.Cast<Column>().Count(c => !string.IsNullOrWhiteSpace(c.Description))),
                TablesWithKeys = tables.Count(t => t.Columns.Cast<Column>().Any(c => c.IsKey)),
                TablesWithoutKeys = tables.Count(t => !t.Columns.Cast<Column>().Any(c => c.IsKey))
            };

            context.SetData("dataQualityMetrics", qualityMetrics);

            // Calculate coverage percentages
            var tableCoverage = tables.Count > 0
                ? (double)qualityMetrics.TablesWithDescriptions / tables.Count * 100
                : 0;

            var columnCoverage = qualityMetrics.TotalColumns > 0
                ? (double)qualityMetrics.ColumnsWithDescriptions / qualityMetrics.TotalColumns * 100
                : 0;

            context.SharedState["tableCoveragePercentage"] = tableCoverage;
            context.SharedState["columnCoveragePercentage"] = columnCoverage;

            // PHASE 1 REFACTOR: AI sampling removed - pure quality metrics extraction only

            _logger?.LogInformation(
                "Phase 10 complete: Table coverage={TableCoverage:F1}%, Column coverage={ColumnCoverage:F1}%",
                tableCoverage, columnCoverage);

            result.Success = true;
            result.Data = new
            {
                TableCoveragePercentage = tableCoverage,
                ColumnCoveragePercentage = columnCoverage,
                QualityMetrics = qualityMetrics
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Phase 10 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }
}
