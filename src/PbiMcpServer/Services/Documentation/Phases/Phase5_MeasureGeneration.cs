using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Analyzers;
using PbiMcpServer.Services.Documentation.Phases;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Services.AI;
using System.Text.Json;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 5: Actionable Measure Generation
/// Generates 50+ measure candidates organized by phase and stakeholder
/// </summary>
public class Phase5_MeasureGeneration : IAnalysisPhase
{
    private readonly IMeasureAnalyzer _measureAnalyzer;
    private readonly IClaudeSamplingService _ai;
    private readonly ILogger<Phase5_MeasureGeneration>? _logger;

    public string PhaseName => "Semantic & Analytical Expansion";
    public int PhaseNumber => 7;

    public Phase5_MeasureGeneration(
        IMeasureAnalyzer measureAnalyzer,
        IClaudeSamplingService ai,
        ILogger<Phase5_MeasureGeneration>? logger = null)
    {
        _measureAnalyzer = measureAnalyzer;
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
            _logger?.LogInformation("Phase 5: Measure Generation started");

            var tables = context.GetData<List<TableAnalysis>>("tables");
            if (tables == null)
            {
                throw new InvalidOperationException("Tables not found in context. Phase 1 must run first.");
            }

            // PHASE 1 REFACTOR: AI sampling removed - pure measure inventory extraction only
            // Generate measure candidates (50+ measures organized by phase)
            // TODO: Enhance with pharmaceutical-specific measures (TAMC, TYMC, endotoxin patterns)
            // TODO: Generate Phase 1 measures (Total Lots, Total Tests, In-Spec %)
            // TODO: Generate Phase 2 measures (Action Limit %, Alert Limit %)
            // TODO: Generate Phase 3 measures (MTD, QTD, YTD, YoY)
            // TODO: Generate Phase 4 measures (Cycle Time, Lead Time, SLA %)
            // TODO: Generate Phase 5 measures (Composite scores, trend detection)
            // TODO: Categorize by stakeholder (Exec, QC, Prod, Analyst)
            var measureCandidates = await _measureAnalyzer.GenerateMeasureCandidatesAsync(
                context.Model,
                tables,
                cancellationToken);

            context.SetData("measureCandidates", measureCandidates);

            var phase1Count = measureCandidates.Count(m => m.Phase == 1);
            var phase2Count = measureCandidates.Count(m => m.Phase == 2);

            _logger?.LogInformation(
                "Phase 5 complete: {TotalCount} measures (Phase1={P1}, Phase2={P2})",
                measureCandidates.Count, phase1Count, phase2Count);

            result.Success = true;
            result.Data = new
            {
                TotalCandidates = measureCandidates.Count,
                Phase1Candidates = phase1Count,
                Phase2Candidates = phase2Count
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Phase 5 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }
}
