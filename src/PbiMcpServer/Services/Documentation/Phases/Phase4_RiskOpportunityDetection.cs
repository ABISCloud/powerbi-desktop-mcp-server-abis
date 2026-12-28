using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Analyzers;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Services.AI;
using System.Text.Json;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 4: Risk & Opportunity Detection
/// Identifies performance risks, design issues, and optimization opportunities
/// </summary>
public class Phase4_RiskOpportunityDetection : IAnalysisPhase
{
    private readonly IRelationshipAnalyzer _relationshipAnalyzer;
    private readonly IClaudeSamplingService _ai;
    private readonly ILogger<Phase4_RiskOpportunityDetection>? _logger;

    public string PhaseName => "Technical Risk & Performance Reality";
    public int PhaseNumber => 6;

    public Phase4_RiskOpportunityDetection(
        IRelationshipAnalyzer relationshipAnalyzer,
        IClaudeSamplingService ai,
        ILogger<Phase4_RiskOpportunityDetection>? logger = null)
    {
        _relationshipAnalyzer = relationshipAnalyzer;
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
            _logger?.LogInformation("Phase 4: Risk & Opportunity Detection started");

            // PHASE 1 REFACTOR: AI sampling removed - pure metrics extraction only
            var assessment = new RiskAssessment();
            var relationships = await _relationshipAnalyzer.AnalyzeRelationshipsAsync(context.Model);

            // Detect data type mismatches
            foreach (var relationship in relationships)
            {
                if (_relationshipAnalyzer.DetectDataTypeMismatch(relationship))
                {
                    // Cast to SingleColumnRelationship to access FromColumn/ToColumn
                    var singleColumnRel = relationship as SingleColumnRelationship;
                    assessment.DataTypeMismatches.Add(new DataTypeMismatch
                    {
                        RelationshipName = relationship.Name,
                        FromColumn = singleColumnRel?.FromColumn?.Name ?? "Unknown",
                        ToColumn = singleColumnRel?.ToColumn?.Name ?? "Unknown",
                        FromType = singleColumnRel?.FromColumn?.DataType.ToString() ?? "Unknown",
                        ToType = singleColumnRel?.ToColumn?.DataType.ToString() ?? "Unknown"
                    });
                }

                // Validate cardinality
                if (!_relationshipAnalyzer.ValidateCardinality(relationship))
                {
                    result.Warnings.Add(
                        $"Relationship '{relationship.Name}' has non-standard cardinality");
                }
            }

            // Detect performance risks (DirectQuery tables, large tables, etc.)
            var tables = context.Model.Tables.Cast<Table>().ToList();
            foreach (var table in tables)
            {
                // Check for DirectQuery performance risk
                var partitions = table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>().ToList();
                if (partitions.Any(p => p.Mode == ModeType.DirectQuery))
                {
                    assessment.PerformanceRisks.Add(new PerformanceRisk
                    {
                        TableName = table.Name,
                        RiskType = "DirectQuery",
                        Description = "Table uses DirectQuery mode which may impact query performance",
                        Severity = "Medium"
                    });
                }

                // Check for very large column count
                if (table.Columns.Count > 100)
                {
                    assessment.PerformanceRisks.Add(new PerformanceRisk
                    {
                        TableName = table.Name,
                        RiskType = "Large Column Count",
                        Description = $"Table has {table.Columns.Count} columns which may impact performance",
                        Severity = "Low"
                    });
                }
            }

            context.SetData("riskAssessment", assessment);

            _logger?.LogInformation(
                "Phase 4 complete: {RiskCount} risks, {MismatchCount} data type mismatches",
                assessment.PerformanceRisks.Count, assessment.DataTypeMismatches.Count);

            result.Success = true;
            result.Data = assessment;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Phase 4 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }
}
