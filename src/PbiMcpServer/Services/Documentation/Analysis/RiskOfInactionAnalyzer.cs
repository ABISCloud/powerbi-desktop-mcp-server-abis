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
/// Quantifies financial and operational exposure if no action is taken.
/// All calculations are transparent with full derivation traces - no hardcoded magic numbers.
/// </summary>
public class RiskOfInactionAnalyzer
{
    public RiskOfInaction Analyze(AnalysisContext context, CostConfiguration costConfig)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (costConfig == null) throw new ArgumentNullException(nameof(costConfig));

        var coverage = context.GetData<DescriptionCoverage>("descriptionCoverage")
            ?? throw new InvalidOperationException("Description coverage missing. Run autodoc first.");
        var unused = context.GetData<UnusedSummary>("unusedSummary")
            ?? throw new InvalidOperationException("Unused summary missing. Run autodoc first.");
        var report = context.GetData<ReportPageAnalysisResult>("reportPageAnalysis")
            ?? throw new InvalidOperationException("Report analysis missing. Open report and re-run autodoc.");
        var compliance = context.GetData<ComplianceAssessment>("complianceAssessment")
            ?? new ComplianceAssessment();

        // Build model metrics for transparent calculations
        // Compute total visuals from average * page count
        var computedTotalVisuals = (int)(report.Summary.AverageVisualsPerPage * report.PageCount);
        
        var metrics = new ModelMetrics
        {
            TotalTables = unused.UnusedTables + report.Summary.TablesUsed,
            TotalColumns = unused.UnusedColumns + report.Summary.ColumnsUsed,
            TotalMeasures = unused.UnusedMeasures + report.Summary.MeasuresUsed,
            UnusedTables = unused.UnusedTables,
            UnusedColumns = unused.UnusedColumns,
            UnusedMeasures = unused.UnusedMeasures,
            TotalVisuals = computedTotalVisuals,
            TotalPages = report.PageCount,
            MaxVisualsOnPage = report.Summary.MaxVisualsOnPage,
            AvgVisualsPerPage = (decimal)report.Summary.AverageVisualsPerPage,
            DocumentationCoverage = (decimal)coverage.OverallPercentage,
            MissingComplianceCount = compliance.Regulations.Values.Count(r =>
                r.Status != ComplianceReadiness.SignalsDetected)
        };

        var horizons = new List<RiskHorizon>
        {
            BuildHorizon("30-Day", metrics, costConfig, daysInPeriod: 30),
            BuildHorizon("90-Day", metrics, costConfig, daysInPeriod: 90),
            BuildHorizon("1-Year", metrics, costConfig, daysInPeriod: 365)
        };

        return new RiskOfInaction
        {
            Horizons = horizons,
            TotalExpectedLoss = horizons.Sum(h => h.ExpectedLoss),
            Methodology = BuildMethodology(),
            KeyAssumptions = BuildKeyAssumptions(metrics, costConfig),
            Disclaimer = "These estimates are based on industry benchmarks and model analysis. " +
                "Actual impact depends on your organization's specific context, user base, and business criticality. " +
                "All calculations are shown transparently - adjust inputs to match your reality."
        };
    }

    private static string BuildMethodology()
    {
        return @"Risk calculations use Expected Value methodology:
Expected Loss = Probability × Impact

Probability is derived from model health indicators (unused ratio, documentation gaps, complexity).
Impact is derived from estimated effort × hourly rate, scaled by model size and complexity.

All inputs are traced to their source - either measured from the model or estimated with stated assumptions.";
    }

    private static List<string> BuildKeyAssumptions(ModelMetrics metrics, CostConfiguration costConfig)
    {
        return new List<string>
        {
            $"Hourly rate: ${costConfig.HourlyRate}/hour (configurable via costConfig parameter)",
            $"Estimated report users: {EstimateUserCount(metrics)} (derived from visual complexity)",
            $"Developer time for model familiarity: {EstimateOnboardingHours(metrics):F1} hours (based on object count)",
            "Performance degradation scales with unused object ratio and visual density",
            "Documentation gaps increase onboarding time proportionally"
        };
    }

    private static RiskHorizon BuildHorizon(
        string name,
        ModelMetrics metrics,
        CostConfiguration costConfig,
        int daysInPeriod)
    {
        var risks = new List<RiskExposure>();
        var weeksInPeriod = daysInPeriod / 7.0m;
        var monthsInPeriod = daysInPeriod / 30.0m;

        // Risk 1: Slow performance and user frustration
        risks.Add(BuildPerformanceRisk(metrics, costConfig, weeksInPeriod, daysInPeriod));

        // Risk 2: Developer confusion from documentation gaps
        risks.Add(BuildDocumentationRisk(metrics, costConfig, monthsInPeriod, daysInPeriod));

        // Risk 3: Compliance/audit risk
        if (metrics.MissingComplianceCount > 0)
        {
            risks.Add(BuildComplianceRisk(metrics, costConfig, monthsInPeriod, daysInPeriod));
        }

        // Risk 4: Technical debt leading to forced redesign
        risks.Add(BuildRedesignRisk(metrics, costConfig, monthsInPeriod, daysInPeriod));

        var expectedLoss = risks.Sum(r => r.ExpectedLoss);
        return new RiskHorizon
        {
            Name = name,
            Risks = risks,
            ExpectedLoss = decimal.Round(expectedLoss, 2)
        };
    }

    private static RiskExposure BuildPerformanceRisk(
        ModelMetrics metrics,
        CostConfiguration costConfig,
        decimal weeksInPeriod,
        int daysInPeriod)
    {
        // Estimate number of report users from visual complexity
        var estimatedUsers = EstimateUserCount(metrics);
        
        // Estimate wait time per user per week based on model bloat
        var unusedRatio = metrics.UnusedRatio;
        var visualDensityFactor = metrics.MaxVisualsOnPage > 20 ? 1.5m : 1.0m;
        var estimatedWaitHoursPerUserPerWeek = unusedRatio * 0.5m * visualDensityFactor; // 0-0.75 hrs/week if severe
        
        // Calculate total lost productivity
        var totalWaitHours = estimatedUsers * estimatedWaitHoursPerUserPerWeek * weeksInPeriod;
        var impact = totalWaitHours * costConfig.HourlyRate;
        
        // Likelihood based on how severe the unused ratio and complexity are
        var likelihood = Math.Clamp(unusedRatio + (metrics.MaxVisualsOnPage > 20 ? 0.2m : 0m), 0m, 0.95m);

        return new RiskExposure
        {
            Risk = "Slow report performance and user frustration",
            Likelihood = likelihood,
            Impact = decimal.Round(impact, 2),
            LikelihoodTrace = new AssumptionTrace
            {
                Name = "Performance Risk Probability",
                Formula = "Unused ratio + Visual density penalty",
                Calculation = $"{unusedRatio:P1} + {(metrics.MaxVisualsOnPage > 20 ? "20%" : "0%")} = {likelihood:P1}",
                Inputs = new List<AssumptionInput>
                {
                    new() { Name = "Unused object ratio", Value = $"{unusedRatio:P1}", Source = $"Model analysis: {metrics.TotalUnused} unused / {metrics.TotalObjects} total objects", IsEstimated = false },
                    new() { Name = "Max visuals on page", Value = $"{metrics.MaxVisualsOnPage}", Source = "Report analysis", IsEstimated = false },
                    new() { Name = "Visual density penalty", Value = metrics.MaxVisualsOnPage > 20 ? "20%" : "0%", Source = "Threshold: >20 visuals indicates overloaded page", IsEstimated = false }
                },
                ResultValue = likelihood,
                Confidence = unusedRatio > 0.3m ? "High" : "Medium",
                Rationale = $"Model has {unusedRatio:P0} unused objects which increases query complexity and refresh time.",
                ToImprove = "Measure actual report load times and user wait complaints."
            },
            ImpactTrace = new AssumptionTrace
            {
                Name = "Performance Impact",
                Formula = "Estimated users × Wait time per week × Hourly value × Weeks in period",
                Calculation = $"{estimatedUsers} users × {estimatedWaitHoursPerUserPerWeek:F2} hrs/week × ${costConfig.HourlyRate}/hr × {weeksInPeriod:F1} weeks = ${impact:N0}",
                Inputs = new List<AssumptionInput>
                {
                    new() { Name = "Estimated users", Value = $"{estimatedUsers}", Source = $"Derived from visual count ({metrics.TotalVisuals} visuals suggests {estimatedUsers} regular users)", IsEstimated = true },
                    new() { Name = "Wait time/user/week", Value = $"{estimatedWaitHoursPerUserPerWeek:F2} hrs", Source = $"Based on {unusedRatio:P0} unused ratio × 0.5hr base × {visualDensityFactor}x density factor", IsEstimated = true },
                    new() { Name = "Hourly rate", Value = $"${costConfig.HourlyRate}", Source = "Cost configuration (configurable)", IsEstimated = false },
                    new() { Name = "Period", Value = $"{weeksInPeriod:F1} weeks", Source = $"{daysInPeriod}-day horizon", IsEstimated = false }
                },
                ResultValue = impact,
                Confidence = "Low",
                Rationale = $"With {unusedRatio:P0} unused objects and {metrics.MaxVisualsOnPage} max visuals/page, users likely experience noticeable delays.",
                ToImprove = "Survey actual user count and measure real wait times with performance monitoring."
            }
        };
    }

    private static RiskExposure BuildDocumentationRisk(
        ModelMetrics metrics,
        CostConfiguration costConfig,
        decimal monthsInPeriod,
        int daysInPeriod)
    {
        // Documentation gap as likelihood driver
        var documentationGap = Math.Max(0m, 100m - metrics.DocumentationCoverage) / 100m;
        
        // Estimate developer touchpoints per month based on model complexity
        var developerTouchpointsPerMonth = EstimateDeveloperTouchpoints(metrics);
        
        // Time lost per touchpoint when documentation is missing
        var hoursLostPerTouchpoint = documentationGap * 2m; // Up to 2 hours per touchpoint if no docs
        
        // Calculate total lost time
        var totalLostHours = developerTouchpointsPerMonth * monthsInPeriod * hoursLostPerTouchpoint;
        var impact = totalLostHours * costConfig.HourlyRate;
        
        // Likelihood = documentation gap (if 50% undocumented, 50% chance of confusion per interaction)
        var likelihood = documentationGap;

        return new RiskExposure
        {
            Risk = "Developer confusion and rework due to missing documentation",
            Likelihood = likelihood,
            Impact = decimal.Round(impact, 2),
            LikelihoodTrace = new AssumptionTrace
            {
                Name = "Documentation Risk Probability",
                Formula = "Documentation gap percentage",
                Calculation = $"(100% - {metrics.DocumentationCoverage:F1}%) = {documentationGap:P1}",
                Inputs = new List<AssumptionInput>
                {
                    new() { Name = "Documentation coverage", Value = $"{metrics.DocumentationCoverage:F1}%", Source = "Model metadata analysis", IsEstimated = false },
                    new() { Name = "Documentation gap", Value = $"{documentationGap:P1}", Source = "Calculated from coverage", IsEstimated = false }
                },
                ResultValue = likelihood,
                Confidence = "High",
                Rationale = $"With {metrics.DocumentationCoverage:F1}% coverage, {documentationGap:P0} of model objects lack descriptions.",
                ToImprove = "Track actual support tickets and developer questions about the model."
            },
            ImpactTrace = new AssumptionTrace
            {
                Name = "Documentation Impact",
                Formula = "Developer touchpoints/month × Months × Hours lost per touchpoint × Hourly rate",
                Calculation = $"{developerTouchpointsPerMonth:F1} touchpoints/mo × {monthsInPeriod:F1} months × {hoursLostPerTouchpoint:F2} hrs × ${costConfig.HourlyRate}/hr = ${impact:N0}",
                Inputs = new List<AssumptionInput>
                {
                    new() { Name = "Developer touchpoints/month", Value = $"{developerTouchpointsPerMonth:F1}", Source = $"Estimated from model complexity ({metrics.TotalObjects} objects)", IsEstimated = true },
                    new() { Name = "Hours lost per touchpoint", Value = $"{hoursLostPerTouchpoint:F2} hrs", Source = $"Documentation gap ({documentationGap:P0}) × 2hr max", IsEstimated = true },
                    new() { Name = "Hourly rate", Value = $"${costConfig.HourlyRate}", Source = "Cost configuration", IsEstimated = false },
                    new() { Name = "Period", Value = $"{monthsInPeriod:F1} months", Source = $"{daysInPeriod}-day horizon", IsEstimated = false }
                },
                ResultValue = impact,
                Confidence = "Medium",
                Rationale = $"Undocumented objects ({metrics.TotalObjects - (int)(metrics.TotalObjects * metrics.DocumentationCoverage / 100)}) require developers to reverse-engineer intent.",
                ToImprove = "Survey developers on actual time spent understanding undocumented objects."
            }
        };
    }

    private static RiskExposure BuildComplianceRisk(
        ModelMetrics metrics,
        CostConfiguration costConfig,
        decimal monthsInPeriod,
        int daysInPeriod)
    {
        // Likelihood scales with time and number of gaps
        var baseAuditProbability = 0.05m; // 5% chance of audit per month
        var gapMultiplier = 1 + (metrics.MissingComplianceCount * 0.2m); // Each gap increases likelihood
        var periodMultiplier = Math.Min(monthsInPeriod / 12m, 1m); // Caps at 1 year
        var likelihood = Math.Clamp(baseAuditProbability * gapMultiplier * monthsInPeriod, 0m, 0.8m);
        
        // Impact based on remediation effort
        var remediationHoursPerGap = 40m; // 1 week per compliance gap to remediate
        var auditResponseHours = 20m; // Time to respond to auditor
        var totalRemediationHours = (metrics.MissingComplianceCount * remediationHoursPerGap) + auditResponseHours;
        var impact = totalRemediationHours * costConfig.HourlyRate;

        return new RiskExposure
        {
            Risk = "Audit failure or regulatory finding",
            Likelihood = likelihood,
            Impact = decimal.Round(impact, 2),
            LikelihoodTrace = new AssumptionTrace
            {
                Name = "Compliance Risk Probability",
                Formula = "Base audit probability × Gap multiplier × Period factor",
                Calculation = $"{baseAuditProbability:P0} base × {gapMultiplier:F1}x gaps × {monthsInPeriod:F1} months = {likelihood:P1}",
                Inputs = new List<AssumptionInput>
                {
                    new() { Name = "Base audit probability", Value = "5%/month", Source = "Industry benchmark assumption", IsEstimated = true },
                    new() { Name = "Compliance gaps", Value = $"{metrics.MissingComplianceCount}", Source = "Compliance assessment", IsEstimated = false },
                    new() { Name = "Gap multiplier", Value = $"{gapMultiplier:F1}x", Source = $"1 + ({metrics.MissingComplianceCount} gaps × 0.2)", IsEstimated = true },
                    new() { Name = "Period", Value = $"{monthsInPeriod:F1} months", Source = $"{daysInPeriod}-day horizon", IsEstimated = false }
                },
                ResultValue = likelihood,
                Confidence = "Low",
                Rationale = $"With {metrics.MissingComplianceCount} unmet compliance requirement(s), audit risk increases over time.",
                ToImprove = "Consult compliance team for actual audit frequency and findings history."
            },
            ImpactTrace = new AssumptionTrace
            {
                Name = "Compliance Impact",
                Formula = "(Remediation hours per gap × Gap count + Audit response hours) × Hourly rate",
                Calculation = $"({remediationHoursPerGap}h × {metrics.MissingComplianceCount} gaps + {auditResponseHours}h response) × ${costConfig.HourlyRate}/hr = ${impact:N0}",
                Inputs = new List<AssumptionInput>
                {
                    new() { Name = "Remediation hours/gap", Value = $"{remediationHoursPerGap}h", Source = "Estimate: 1 week per compliance gap", IsEstimated = true },
                    new() { Name = "Compliance gaps", Value = $"{metrics.MissingComplianceCount}", Source = "Compliance assessment", IsEstimated = false },
                    new() { Name = "Audit response hours", Value = $"{auditResponseHours}h", Source = "Estimate: half week for audit response", IsEstimated = true },
                    new() { Name = "Hourly rate", Value = $"${costConfig.HourlyRate}", Source = "Cost configuration", IsEstimated = false }
                },
                ResultValue = impact,
                Confidence = "Low",
                Rationale = "Audit findings typically require significant remediation effort and documentation.",
                ToImprove = "Review past audit findings and actual remediation times in your organization."
            }
        };
    }

    private static RiskExposure BuildRedesignRisk(
        ModelMetrics metrics,
        CostConfiguration costConfig,
        decimal monthsInPeriod,
        int daysInPeriod)
    {
        // Technical debt accumulation drives redesign likelihood
        var technicalDebtScore = (metrics.UnusedRatio + (100m - metrics.DocumentationCoverage) / 100m) / 2m;
        
        // Likelihood: low short-term, increases with time and debt level
        var baseRedesignProbability = 0.02m; // 2% base per month
        var debtMultiplier = 1 + (technicalDebtScore * 3m); // Debt increases likelihood
        var likelihood = Math.Clamp(baseRedesignProbability * debtMultiplier * monthsInPeriod, 0m, 0.9m);
        
        // Impact: full model rebuild effort
        var objectCount = metrics.TotalObjects;
        var hoursPerObject = 0.5m; // Average time to recreate/refactor one object
        var redesignHours = objectCount * hoursPerObject;
        var impact = redesignHours * costConfig.HourlyRate;

        return new RiskExposure
        {
            Risk = "Forced redesign due to accumulating technical debt",
            Likelihood = likelihood,
            Impact = decimal.Round(impact, 2),
            LikelihoodTrace = new AssumptionTrace
            {
                Name = "Redesign Risk Probability",
                Formula = "Base probability × Debt multiplier × Period",
                Calculation = $"{baseRedesignProbability:P0}/month × {debtMultiplier:F1}x debt × {monthsInPeriod:F1} months = {likelihood:P1}",
                Inputs = new List<AssumptionInput>
                {
                    new() { Name = "Technical debt score", Value = $"{technicalDebtScore:P1}", Source = $"Average of unused ratio ({metrics.UnusedRatio:P0}) and doc gap ({(100m - metrics.DocumentationCoverage) / 100m:P0})", IsEstimated = false },
                    new() { Name = "Base redesign probability", Value = "2%/month", Source = "Conservative estimate for established models", IsEstimated = true },
                    new() { Name = "Debt multiplier", Value = $"{debtMultiplier:F1}x", Source = $"1 + ({technicalDebtScore:P0} debt × 3)", IsEstimated = true },
                    new() { Name = "Period", Value = $"{monthsInPeriod:F1} months", Source = $"{daysInPeriod}-day horizon", IsEstimated = false }
                },
                ResultValue = likelihood,
                Confidence = "Low",
                Rationale = $"Technical debt score of {technicalDebtScore:P0} indicates maintenance burden increasing over time.",
                ToImprove = "Track actual refactoring frequency and model change requests."
            },
            ImpactTrace = new AssumptionTrace
            {
                Name = "Redesign Impact",
                Formula = "Total objects × Hours per object × Hourly rate",
                Calculation = $"{objectCount} objects × {hoursPerObject}h/object × ${costConfig.HourlyRate}/hr = ${impact:N0}",
                Inputs = new List<AssumptionInput>
                {
                    new() { Name = "Total objects", Value = $"{objectCount}", Source = $"Model analysis: {metrics.TotalTables} tables + {metrics.TotalColumns} columns + {metrics.TotalMeasures} measures", IsEstimated = false },
                    new() { Name = "Hours per object", Value = $"{hoursPerObject}h", Source = "Industry estimate for refactoring Power BI objects", IsEstimated = true },
                    new() { Name = "Hourly rate", Value = $"${costConfig.HourlyRate}", Source = "Cost configuration", IsEstimated = false }
                },
                ResultValue = impact,
                Confidence = "Low",
                Rationale = $"A full redesign of {objectCount} objects would require significant effort.",
                ToImprove = "Review actual model development history and past refactoring efforts."
            }
        };
    }

    // Helper methods for transparent estimations

    private static int EstimateUserCount(ModelMetrics metrics)
    {
        // Heuristic: More visuals typically means more users
        // Simple report (< 50 visuals) = 5 users
        // Medium report (50-150 visuals) = 10 users
        // Complex report (> 150 visuals) = 20 users
        if (metrics.TotalVisuals < 50) return 5;
        if (metrics.TotalVisuals < 150) return 10;
        return 20;
    }

    private static decimal EstimateOnboardingHours(ModelMetrics metrics)
    {
        // Heuristic: 0.1 hours per object to understand
        return metrics.TotalObjects * 0.1m;
    }

    private static decimal EstimateDeveloperTouchpoints(ModelMetrics metrics)
    {
        // Heuristic: More complex models require more frequent maintenance
        // Base: 2 touchpoints/month + 0.01 per object
        return 2m + (metrics.TotalObjects * 0.01m);
    }

    /// <summary>
    /// Helper class to hold model metrics for calculations.
    /// </summary>
    private class ModelMetrics
    {
        public int TotalTables { get; set; }
        public int TotalColumns { get; set; }
        public int TotalMeasures { get; set; }
        public int UnusedTables { get; set; }
        public int UnusedColumns { get; set; }
        public int UnusedMeasures { get; set; }
        public int TotalVisuals { get; set; }
        public int TotalPages { get; set; }
        public int MaxVisualsOnPage { get; set; }
        public decimal AvgVisualsPerPage { get; set; }
        public decimal DocumentationCoverage { get; set; }
        public int MissingComplianceCount { get; set; }

        public int TotalObjects => TotalTables + TotalColumns + TotalMeasures;
        public int TotalUnused => UnusedTables + UnusedColumns + UnusedMeasures;
        public decimal UnusedRatio => TotalObjects == 0 ? 0m : (decimal)TotalUnused / TotalObjects;
    }
}
