using System;
using System.Collections.Generic;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Models.Documentation.Faq;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation.Analysis;

/// <summary>
/// Maps findings to stakeholder-specific impact levels.
/// </summary>
public class StakeholderImpactMapper
{
    public StakeholderImpactMatrix Map(AnalysisContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));

        var coverage = context.GetData<DescriptionCoverage>("descriptionCoverage")
            ?? throw new InvalidOperationException("Description coverage missing. Run autodoc first.");
        var unused = context.GetData<UnusedSummary>("unusedSummary")
            ?? throw new InvalidOperationException("Unused summary missing. Run autodoc first.");
        var report = context.GetData<ReportPageAnalysisResult>("reportPageAnalysis")
            ?? throw new InvalidOperationException("Report analysis missing. Open report and re-run autodoc.");

        var impacts = new List<StakeholderImpactRow>();

        var unusedObjects = unused.UnusedColumns + unused.UnusedMeasures + unused.UnusedTables;
        if (unusedObjects > 0)
        {
            impacts.Add(new StakeholderImpactRow
            {
                Finding = $"{unusedObjects} unused objects (tables/columns/measures)",
                RecommendedOwner = "Developer"
            });
        }

        if (coverage.OverallPercentage < 80)
        {
            impacts.Add(new StakeholderImpactRow
            {
                Finding = $"Metadata coverage {coverage.OverallPercentage:F1}%",
                RecommendedOwner = "Shared"
            });
        }

        if (report.Summary.MaxVisualsOnPage > 20)
        {
            impacts.Add(new StakeholderImpactRow
            {
                Finding = $"Report page overloaded ({report.Summary.MaxVisualsOnPage} visuals)",
                RecommendedOwner = "User"
            });
        }

        if (impacts.Count == 0)
        {
            impacts.Add(new StakeholderImpactRow
            {
                Finding = "No critical findings detected.",
                RecommendedOwner = "Shared"
            });
        }

        return new StakeholderImpactMatrix { Impacts = impacts };
    }
}

