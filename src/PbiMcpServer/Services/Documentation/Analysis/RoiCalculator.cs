using System;
using System.Collections.Generic;
using System.Linq;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Models.Documentation.Faq;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation.Analysis;

/// <summary>
/// Estimates investment, savings, and ROI metrics for the business case.
/// </summary>
public class RoiCalculator
{
    public InvestmentSummary EstimateInvestments(
        AnalysisContext context,
        CostConfiguration costConfig)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (costConfig == null) throw new ArgumentNullException(nameof(costConfig));

        var coverage = context.GetData<DescriptionCoverage>("descriptionCoverage")
            ?? throw new InvalidOperationException("Description coverage missing. Run autodoc first.");
        var unused = context.GetData<UnusedSummary>("unusedSummary")
            ?? throw new InvalidOperationException("Unused summary missing. Run autodoc first.");
        var reportAnalysis = context.GetData<ReportPageAnalysisResult>("reportPageAnalysis")
            ?? throw new InvalidOperationException("Report analysis missing. Open report and re-run autodoc.");

        var lineItems = new List<InvestmentLineItem>();

        // Unused cleanup effort scales with unused ratio
        var totalObjects = Math.Max(1, unused.UnusedColumns + unused.UnusedMeasures + unused.UnusedTables + 1);
        var unusedRatio = (unused.UnusedColumns + unused.UnusedMeasures + unused.UnusedTables) / (decimal)totalObjects;
        var cleanupHours = Math.Clamp(unusedRatio * 80m, 20m, 120m);
        lineItems.Add(new InvestmentLineItem
        {
            Recommendation = "Unused validation and cleanup",
            LaborHours = cleanupHours,
            HourlyRate = costConfig.HourlyRate,
            ToolCost = 0
        });

        // Documentation effort based on missing coverage
        var coverageGap = Math.Max(0m, 100m - (decimal)coverage.OverallPercentage);
        var docHours = Math.Clamp(coverageGap / 2m, 10m, 80m);
        lineItems.Add(new InvestmentLineItem
        {
            Recommendation = "Metadata documentation",
            LaborHours = docHours,
            HourlyRate = costConfig.HourlyRate,
            ToolCost = 0
        });

        // Report redesign if pages are overloaded
        var redesignHours = reportAnalysis.Summary.MaxVisualsOnPage > 20
            ? 80m
            : 40m;
        lineItems.Add(new InvestmentLineItem
        {
            Recommendation = "Report redesign and interaction cleanup",
            LaborHours = redesignHours,
            HourlyRate = costConfig.HourlyRate,
            ToolCost = 0
        });

        var totalHours = lineItems.Sum(li => li.LaborHours);
        var totalCost = lineItems.Sum(li => li.Total);

        return new InvestmentSummary
        {
            LineItems = lineItems,
            TotalLaborHours = totalHours,
            TotalCost = totalCost
        };
    }

    public AnnualSavings EstimateAnnualSavings(
        AnalysisContext context,
        CostConfiguration costConfig)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (costConfig == null) throw new ArgumentNullException(nameof(costConfig));

        var coverage = context.GetData<DescriptionCoverage>("descriptionCoverage")
            ?? throw new InvalidOperationException("Description coverage missing. Run autodoc first.");
        var unused = context.GetData<UnusedSummary>("unusedSummary")
            ?? throw new InvalidOperationException("Unused summary missing. Run autodoc first.");
        var reportAnalysis = context.GetData<ReportPageAnalysisResult>("reportPageAnalysis")
            ?? throw new InvalidOperationException("Report analysis missing. Open report and re-run autodoc.");

        // Refresh time savings: proportional to unused ratio and overloaded visuals
        var unusedObjects = unused.UnusedColumns + unused.UnusedMeasures + unused.UnusedTables;
        var usedObjects = reportAnalysis.Summary.TablesUsed + reportAnalysis.Summary.ColumnsUsed + reportAnalysis.Summary.MeasuresUsed;
        var unusedRatio = (unusedObjects + usedObjects) == 0 ? 1m : (decimal)unusedObjects / (unusedObjects + usedObjects);
        var refreshMinutesPerDay = Math.Clamp(unusedRatio * 30m, 10m, 45m);
        var refreshSavings = refreshMinutesPerDay * costConfig.RefreshCostPerMinute * 260m; // working days

        // Developer productivity: driven by documentation gap
        var coverageGap = Math.Max(0m, 100m - (decimal)coverage.OverallPercentage);
        var devHoursPerWeek = Math.Clamp(coverageGap / 20m, 1m, 4m);
        var developerProductivity = devHoursPerWeek * costConfig.HourlyRate * 52m;

        // Storage optimization: assume 10 GB baseline and reduction proportional to unused ratio
        var baselineGb = 10m;
        var storageSavings = baselineGb * unusedRatio * costConfig.StorageCostPerGbMonth * 12m;

        // Support cost reduction: driven by documentation and report usability
        var supportTicketsPerWeek = coverageGap > 50 ? 5 : 3;
        var supportMinutes = reportAnalysis.Summary.MaxVisualsOnPage > 20 ? 30 : 15;
        var reducedSupportCost = supportTicketsPerWeek * supportMinutes / 60m * costConfig.SupportTicketCost * 52m;

        return new AnnualSavings
        {
            RefreshTimeSavings = decimal.Round(refreshSavings, 2),
            DeveloperProductivity = decimal.Round(developerProductivity, 2),
            StorageOptimization = decimal.Round(storageSavings, 2),
            ReducedSupportCost = decimal.Round(reducedSupportCost, 2)
        };
    }

    public RoiAnalysis CalculateRoi(
        InvestmentSummary investment,
        AnnualSavings savings,
        CostConfiguration costConfig)
    {
        if (investment == null) throw new ArgumentNullException(nameof(investment));
        if (savings == null) throw new ArgumentNullException(nameof(savings));
        if (costConfig == null) throw new ArgumentNullException(nameof(costConfig));

        var annualSavings = savings.TotalAnnualSavings;
        if (annualSavings <= 0)
        {
            throw new InvalidOperationException("Annual savings must be positive to compute ROI.");
        }

        var paybackMonths = investment.TotalCost <= 0
            ? 0
            : (investment.TotalCost / (annualSavings / 12m));

        var year1Roi = investment.TotalCost <= 0
            ? 0
            : ((annualSavings - investment.TotalCost) / investment.TotalCost) * 100m;

        var npv = CalculateThreeYearNpv(annualSavings, investment.TotalCost, costConfig);

        return new RoiAnalysis
        {
            PaybackPeriodMonths = decimal.Round(paybackMonths, 2),
            Year1RoiPercent = decimal.Round(year1Roi, 2),
            ThreeYearNpv = decimal.Round(npv, 2)
        };
    }

    private static decimal CalculateThreeYearNpv(
        decimal annualSavings,
        decimal upfrontCost,
        CostConfiguration costConfig)
    {
        var discount = costConfig.DiscountRate <= 0 ? 0.08m : costConfig.DiscountRate;
        var years = Math.Max(1, costConfig.ProjectionYears);

        decimal npv = -upfrontCost;
        for (var year = 1; year <= years; year++)
        {
            npv += annualSavings / (decimal)Math.Pow((double)(1 + discount), year);
        }

        return npv;
    }
}

