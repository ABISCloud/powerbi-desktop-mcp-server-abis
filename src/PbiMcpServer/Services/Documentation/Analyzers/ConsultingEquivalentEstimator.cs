using Microsoft.AnalysisServices.Tabular;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Estimates consulting-equivalent effort in hours for documentation and analysis.
/// Calibrated with consulting-realistic coefficients.
/// </summary>
public class ConsultingEquivalentEstimator
{
    private const double BASE_ANALYSIS_HOURS = 12.0;
    private const double HOURS_PER_TABLE = 1.0;
    private const double HOURS_PER_RELATIONSHIP = 0.5;
    private const double BUSINESS_PROCESS_HOURS = 12.0;
    private const double COMPLIANCE_HOURS = 12.0;
    private const double TECHNICAL_DOCUMENTATION_HOURS = 16.0;
    private const double REVIEW_FORMATTING_HOURS = 8.0;

    private readonly ILogger<ConsultingEquivalentEstimator>? _logger;

    public ConsultingEquivalentEstimator(ILogger<ConsultingEquivalentEstimator>? logger = null)
    {
        _logger = logger;
    }

    public double EstimateHours(
        int tableCount,
        int relationshipCount,
        int measureCount,
        int columnCount,
        bool hasProcessFlow,
        bool hasComplianceAssessment)
    {
        _logger?.LogInformation("Estimating consulting-equivalent hours: Tables={Tables}, Relationships={Relationships}, Measures={Measures}, Columns={Columns}, HasProcessFlow={HasProcessFlow}, HasCompliance={HasCompliance}",
            tableCount, relationshipCount, measureCount, columnCount, hasProcessFlow, hasComplianceAssessment);

        double hours = 0;

        hours += BASE_ANALYSIS_HOURS;
        var tableHours = tableCount * HOURS_PER_TABLE;
        hours += tableHours;

        var relationshipHours = relationshipCount * HOURS_PER_RELATIONSHIP;
        hours += relationshipHours;

        hours += hasProcessFlow ? BUSINESS_PROCESS_HOURS : BUSINESS_PROCESS_HOURS * 0.75;
        if (hasComplianceAssessment)
        {
            hours += COMPLIANCE_HOURS;
        }

        hours += TECHNICAL_DOCUMENTATION_HOURS;
        hours += REVIEW_FORMATTING_HOURS;

        // Complexity adjustments
        if (columnCount > 200)
        {
            var complexityHours = (columnCount - 200) / 100.0 * 2.0; // +2 hours per 100 columns over 200
            hours += complexityHours;
        }

        if (measureCount > 0)
        {
            var measureHours = measureCount * 0.1; // 6 minutes per measure for validation/documentation
            hours += measureHours;
        }

        _logger?.LogInformation("Total consulting-equivalent hours estimated: {TotalHours:F2} hours", hours);
        return hours;
    }

    public double EstimateHoursFromContext(AnalysisContext context)
    {
        var tables = context.GetData<List<TableAnalysis>>("tables") ?? new List<TableAnalysis>();
        var relationships = context.GetData<List<Relationship>>("relationships") ?? new List<Relationship>();
        var measures = context.GetData<List<Measure>>("measures") ?? new List<Measure>();
        var processFlow = context.GetData<ProcessFlow>("processFlow");
        var compliance = context.GetData<ComplianceAssessment>("complianceAssessment");

        var tableCount = tables.Count;
        var relationshipCount = relationships.Count;
        var measureCount = measures.Count;
        var columnCount = tables.Sum(t => t.ColumnCount);

        return EstimateHours(
            tableCount,
            relationshipCount,
            measureCount,
            columnCount,
            processFlow != null,
            compliance != null);
    }
}
