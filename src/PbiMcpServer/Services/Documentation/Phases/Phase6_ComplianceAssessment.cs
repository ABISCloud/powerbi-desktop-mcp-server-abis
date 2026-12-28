using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Phases;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Services.AI;
using System.Text.Json;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 6: Compliance Assessment
/// Assesses compliance with 21 CFR Part 11, GMP, ALCOA+
/// </summary>
public class Phase6_ComplianceAssessment : IAnalysisPhase
{
    private readonly IComplianceValidator _complianceValidator;
    private readonly IClaudeSamplingService _ai;
    private readonly ILogger<Phase6_ComplianceAssessment>? _logger;

    public string PhaseName => "Governance & Regulatory Mapping";
    public int PhaseNumber => 8;

    public Phase6_ComplianceAssessment(
        IComplianceValidator complianceValidator,
        IClaudeSamplingService ai,
        ILogger<Phase6_ComplianceAssessment>? logger = null)
    {
        _complianceValidator = complianceValidator;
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
            _logger?.LogInformation("Phase 6: Compliance Assessment started");

            var domainDetection = context.GetData<DomainDetectionResult>("domainDetection")
                ?? throw new InvalidOperationException("Domain detection result missing from context (Phase 3 must run first).");

            // PHASE 1 REFACTOR: AI sampling removed - pure compliance results extraction only
            // Assess compliance using detected domain
            var assessment = await _complianceValidator.AssessComplianceAsync(
                context.Model,
                domainDetection,
                cancellationToken);

            context.SetData("complianceAssessment", assessment);

            _logger?.LogInformation(
                "Phase 6 complete: {RegCount} regulations assessed, {GapCount} gaps found",
                assessment.Regulations.Count, assessment.Gaps.Count);

            result.Success = true;
            result.Data = assessment;

            if (assessment.Gaps.Any())
            {
                result.Warnings.AddRange(assessment.Gaps);
            }
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Phase 6 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }
}
