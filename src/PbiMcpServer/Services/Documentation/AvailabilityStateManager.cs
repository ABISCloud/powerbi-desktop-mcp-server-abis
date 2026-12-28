using System.Collections.Generic;
using System.Linq;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Phases;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Centralizes detection of data availability for AutoDoc sections.
/// </summary>
public static class AvailabilityStateManager
{
    public static AvailabilityState Build(
        AnalysisContext? context,
        Phase11_CompressionSummary.CompressionSummaryResult? compressionSummary,
        PbiMcpServer.Models.Documentation.Enrichment.ReportPageAnalysisResult? reportAnalysis,
        List<TableMCode>? powerQueryTables,
        ComplianceAssessment? complianceAssessment)
    {
        return new AvailabilityState
        {
            HasVertiPaqStats = compressionSummary != null && compressionSummary.TotalTables > 0,
            HasReportAnalysis = reportAnalysis != null && (reportAnalysis.Pages?.Any() ?? false),
            HasPowerQueryExpressions = powerQueryTables != null && powerQueryTables.Count > 0,
            HasComplianceData = complianceAssessment != null && complianceAssessment.Regulations.Count > 0
        };
    }
}

public sealed class AvailabilityState
{
    public bool HasVertiPaqStats { get; set; }
    public bool HasReportAnalysis { get; set; }
    public bool HasPowerQueryExpressions { get; set; }
    public bool HasComplianceData { get; set; }
}

