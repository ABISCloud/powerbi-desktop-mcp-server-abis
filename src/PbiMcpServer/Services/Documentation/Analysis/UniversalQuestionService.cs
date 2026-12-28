using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Models.Documentation.Faq;
using PbiMcpServer.Models.Documentation.Metadata;
using BusinessCaseModel = PbiMcpServer.Models.Documentation.Faq.BusinessCase;

namespace PbiMcpServer.Services.Documentation.Analysis;

/// <summary>
/// Generates the enhanced v2.0 FAQ covering 16 sections with ROI and business case details.
/// </summary>
public class UniversalQuestionService
{
    private readonly HealthScoreCalculator _healthScoreCalculator;
    private readonly BusinessCaseSynthesizer _businessCaseSynthesizer;
    private readonly RiskOfInactionAnalyzer _riskAnalyzer;
    private readonly StakeholderImpactMapper _impactMapper;

    public UniversalQuestionService(
        HealthScoreCalculator healthScoreCalculator,
        BusinessCaseSynthesizer businessCaseSynthesizer,
        RiskOfInactionAnalyzer riskAnalyzer,
        StakeholderImpactMapper impactMapper)
    {
        _healthScoreCalculator = healthScoreCalculator ?? throw new ArgumentNullException(nameof(healthScoreCalculator));
        _businessCaseSynthesizer = businessCaseSynthesizer ?? throw new ArgumentNullException(nameof(businessCaseSynthesizer));
        _riskAnalyzer = riskAnalyzer ?? throw new ArgumentNullException(nameof(riskAnalyzer));
        _impactMapper = impactMapper ?? throw new ArgumentNullException(nameof(impactMapper));
    }

    public AutodocFaq GenerateFaq(
        AnalysisContext context,
        CostConfiguration costConfig,
        string? previousIterationSummary = null)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (costConfig == null) throw new ArgumentNullException(nameof(costConfig));

        var tables = context.GetData<List<TableAnalysis>>("tables")
            ?? throw new InvalidOperationException("Table analysis missing. Run autodoc first.");
        var measures = context.GetData<List<Measure>>("measures")
            ?? throw new InvalidOperationException("Measure analysis missing. Run autodoc first.");
        var relationships = context.GetData<List<Relationship>>("relationships")
            ?? throw new InvalidOperationException("Relationships missing. Run autodoc first.");
        var report = context.GetData<ReportPageAnalysisResult>("reportPageAnalysis")
            ?? throw new InvalidOperationException("Report analysis missing. Open report and re-run autodoc.");
        var unused = context.GetData<UnusedSummary>("unusedSummary")
            ?? throw new InvalidOperationException("Unused summary missing. Run autodoc first.");
        var riskAssessment = context.GetData<RiskAssessment>("riskAssessment")
            ?? new RiskAssessment();
        var coverage = context.GetData<DescriptionCoverage>("descriptionCoverage")
            ?? new DescriptionCoverage();
        var docScope = BuildScope(tables, relationships, report, measures);

        var health = _healthScoreCalculator.Calculate(context);
        var businessCase = _businessCaseSynthesizer.Build(context, costConfig);
        var riskOfInaction = _riskAnalyzer.Analyze(context, costConfig);
        var stakeholderImpact = _impactMapper.Map(context);

        // #region agent log H4
        // #endregion
        
        var sections = new List<FaqSection>
        {
            BuildExecutiveSummary(health, businessCase),
            BuildIterationDelta(previousIterationSummary),
            BuildPrioritization(health, businessCase),
            BuildStakeholderMatrix(stakeholderImpact),
            BuildScopeCoverage(tables, relationships, report, coverage),
            BuildUsageRelevance(report, unused),
            BuildSafeReduction(unused, relationships),
            BuildCostWeight(unused, report),
            BuildStructureDependencies(relationships, riskAssessment),
            BuildMeasuresLogic(measures, report),
            BuildReportDesign(report),
            BuildQualityMaintainability(coverage, report),
            BuildDecisionSupport(report),
            BuildSuccessCriteria(health, coverage, unused),
            BuildRiskOfInactionSection(riskOfInaction),
            BuildBusinessCaseSection(businessCase),
            BuildDomainCompliance(context)
        };
        
        // #region agent log H4
        try { 
            var sectionSizes = sections.Select(s => new { title = s.Title, questionCount = s.Questions.Count, totalAnswerChars = s.Questions.Sum(q => q.Answer.Length) }).ToList();
        } catch { }
        // #endregion

        var faq = new AutodocFaq
        {
            ModelName = context.Model?.Name ?? "current",
            ModelId = context.Request?.GraphId ?? "current",
            GeneratedAt = DateTime.UtcNow,
            AnalysisScope = docScope,
            OneLineSummary = BuildOneLineSummary(report, unused),
            Health = health,
            BusinessCase = businessCase,
            StakeholderImpact = stakeholderImpact,
            RiskOfInaction = riskOfInaction,
            Sections = sections
        };

        // #region agent log H5
        try { 
            var faqJson = System.Text.Json.JsonSerializer.Serialize(faq);
        } catch { }
        // #endregion

        return faq;
    }

    private static string BuildScope(
        List<TableAnalysis> tables,
        List<Relationship> relationships,
        ReportPageAnalysisResult report,
        List<Measure> measures)
    {
        var columnCount = tables.Sum(t => t.ColumnCount);
        return $"Tables: {tables.Count}, Columns: {columnCount}, Measures: {measures.Count}, Relationships: {relationships.Count}, Report Pages: {report.PageCount}";
    }

    private static string BuildOneLineSummary(ReportPageAnalysisResult report, UnusedSummary unused)
    {
        return $"Used: {report.Summary.TablesUsed} tables, {report.Summary.ColumnsUsed} columns, {report.Summary.MeasuresUsed} measures; Unused: {unused.UnusedTables} tables, {unused.UnusedColumns} columns, {unused.UnusedMeasures} measures.";
    }

    private static FaqSection BuildExecutiveSummary(HealthScore health, BusinessCaseModel businessCase)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Health Score: {health.OverallScore}/100");
        sb.AppendLine($"Strategic Recommendation: {health.Recommendation}");

        var questions = new List<FaqQuestion>
        {
            new()
            {
                Question = "Overall health and recommendation",
                Answer = sb.ToString(),
                Confidence = ConfidenceLevel.High
            },
            new()
            {
                Question = "Top 3 risks with $ impact",
                Answer = string.Join(Environment.NewLine, health.TopRisks.Select(r => $"- {r.Title}: ${r.EstimatedDollarImpact:N0} ({r.Severity})")),
                Confidence = health.TopRisks.Any() ? ConfidenceLevel.High : ConfidenceLevel.Medium
            },
            new()
            {
                Question = "Top 3 quick wins with ROI",
                Answer = string.Join(Environment.NewLine, health.TopQuickWins.Select(q => $"- {q.Action}: {q.EstimatedRoiPercent}% ROI, Effort {q.EstimatedEffort.TotalHours:F1}h")),
                Confidence = health.TopQuickWins.Any() ? ConfidenceLevel.High : ConfidenceLevel.Medium
            },
            new()
            {
                Question = "Business case headline",
                Answer = $"Investment ${businessCase.Investment.TotalCost:N0}, Annual savings ${businessCase.Savings.TotalAnnualSavings:N0}, Payback {businessCase.Roi.PaybackPeriodMonths:F1} months, 3-year NPV ${businessCase.Roi.ThreeYearNpv:N0}.",
                Confidence = ConfidenceLevel.High
            }
        };

        return new FaqSection
        {
            Number = 0,
            Title = "Executive Summary & Health Score",
            Questions = questions
        };
    }

    private static FaqSection BuildIterationDelta(string? previous)
    {
        var answer = string.IsNullOrWhiteSpace(previous)
            ? "No previous iteration found. This appears to be the first run."
            : previous;

        return new FaqSection
        {
            Number = 1,
            Title = "Iteration Delta Analysis",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "What changed since the last run?",
                    Answer = answer,
                    Confidence = string.IsNullOrWhiteSpace(previous) ? ConfidenceLevel.Low : ConfidenceLevel.Medium
                }
            }
        };
    }

    private static FaqSection BuildPrioritization(HealthScore health, BusinessCaseModel businessCase)
    {
        var questions = new List<FaqQuestion>
        {
            new()
            {
                Question = "Immediate, short, medium, and strategic actions",
                Answer = "Use quick wins for Immediate (this week), documentation + unused cleanup for Short-term, report redesign for Medium-term, and architecture review for Strategic.",
                Confidence = ConfidenceLevel.High
            },
            new()
            {
                Question = "Top quick wins with ROI",
                Answer = string.Join(Environment.NewLine, health.TopQuickWins.Select(q => $"- {q.Action}: {q.EstimatedRoiPercent}% ROI, Effort {q.EstimatedEffort.TotalHours:F1}h")),
                Confidence = ConfidenceLevel.High
            },
            new()
            {
                Question = "Investment vs savings summary",
                Answer = $"Investment ${businessCase.Investment.TotalCost:N0} for ${businessCase.Savings.TotalAnnualSavings:N0} annual savings. Payback {businessCase.Roi.PaybackPeriodMonths:F1} months.",
                Confidence = ConfidenceLevel.High
            }
        };

        return new FaqSection
        {
            Number = 2,
            Title = "Prioritization & Next Actions",
            Questions = questions
        };
    }

    private static FaqSection BuildStakeholderMatrix(StakeholderImpactMatrix matrix)
    {
        var answer = string.Join(Environment.NewLine,
            matrix.Impacts.Select(i =>
                $"- {i.Finding} (Exec: {i.ExecutiveImpact}, Dev: {i.DeveloperImpact}, User: {i.UserImpact}, Compliance: {i.ComplianceImpact}) Owner: {i.RecommendedOwner}"));

        return new FaqSection
        {
            Number = 3,
            Title = "Stakeholder Impact Matrix",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "Who is impacted and how?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.High
                }
            }
        };
    }

    private static FaqSection BuildScopeCoverage(
        List<TableAnalysis> tables,
        List<Relationship> relationships,
        ReportPageAnalysisResult report,
        DescriptionCoverage coverage)
    {
        var columnCount = tables.Sum(t => t.ColumnCount);
        var answer = $"Included: {tables.Count} tables, {columnCount} columns, {relationships.Count} relationships, {report.PageCount} pages. Metadata coverage {coverage.OverallPercentage:F1}%";

        return new FaqSection
        {
            Number = 4,
            Title = "Scope & Coverage",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "What is included and excluded?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.High
                }
            }
        };
    }

    private static FaqSection BuildUsageRelevance(ReportPageAnalysisResult report, UnusedSummary unused)
    {
        var answer = $"Used: {report.Summary.TablesUsed} tables, {report.Summary.ColumnsUsed} columns, {report.Summary.MeasuresUsed} measures. Unused: {unused.UnusedTables} tables, {unused.UnusedColumns} columns, {unused.UnusedMeasures} measures.";

        return new FaqSection
        {
            Number = 5,
            Title = "Usage & Relevance",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "What is used and what is unused?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.High
                }
            }
        };
    }

    private static FaqSection BuildSafeReduction(UnusedSummary unused, List<Relationship> relationships)
    {
        var answer = $"Candidates for reduction: {unused.UnusedTables} tables, {unused.UnusedColumns} columns, {unused.UnusedMeasures} measures. Preserve relationship keys to keep {relationships.Count} relationships intact.";

        return new FaqSection
        {
            Number = 6,
            Title = "Safe Reduction",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "What can be removed or hidden safely?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.Medium
                }
            }
        };
    }

    private static FaqSection BuildCostWeight(UnusedSummary unused, ReportPageAnalysisResult report)
    {
        var answer = $"High cost objects: {unused.UnusedColumns} unused columns increase refresh and memory; Max visuals/page {report.Summary.MaxVisualsOnPage} indicates heavy canvas.";

        return new FaqSection
        {
            Number = 7,
            Title = "Cost & Weight",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "Where is cost concentrated?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.Medium
                }
            }
        };
    }

    private static FaqSection BuildStructureDependencies(List<Relationship> relationships, RiskAssessment riskAssessment)
    {
        var bidirectional = relationships.Count(r => r.CrossFilteringBehavior == CrossFilteringBehavior.BothDirections);
        var answer = $"Relationships: {relationships.Count}, bidirectional: {bidirectional}, data type mismatches: {riskAssessment.DataTypeMismatches.Count}.";

        return new FaqSection
        {
            Number = 8,
            Title = "Structure & Dependencies",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "Are relationships minimal and necessary?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.Medium
                }
            }
        };
    }

    private static FaqSection BuildMeasuresLogic(List<Measure> measures, ReportPageAnalysisResult report)
    {
        var used = report.Summary.MeasuresUsed;
        var answer = $"Measures: {measures.Count} total, {used} used in visuals. Rationalize unused measures and group into display folders.";

        return new FaqSection
        {
            Number = 9,
            Title = "Measures & Logic",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "Which measures are used and where are the risks?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.High
                }
            }
        };
    }

    private static FaqSection BuildReportDesign(ReportPageAnalysisResult report)
    {
        var answer = $"Pages: {report.PageCount}, visuals: {report.TotalVisuals}, avg/page: {report.Summary.AverageVisualsPerPage:F1}, max/page: {report.Summary.MaxVisualsOnPage}. Slicers: {report.Summary.SlicerCount}.";

        return new FaqSection
        {
            Number = 10,
            Title = "Report Design & Interaction",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "Are pages overloaded or redundant?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.High
                }
            }
        };
    }

    private static FaqSection BuildQualityMaintainability(DescriptionCoverage coverage, ReportPageAnalysisResult report)
    {
        var answer = $"Metadata coverage {coverage.OverallPercentage:F1}%. Developer handover risk increases with {report.Summary.AverageVisualsPerPage:F1} visuals/page and no documented conventions.";

        return new FaqSection
        {
            Number = 11,
            Title = "Quality & Maintainability",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "What makes this model hard to maintain?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.Medium
                }
            }
        };
    }

    private static FaqSection BuildDecisionSupport(ReportPageAnalysisResult report)
    {
        var answer = $"Decision pages: {report.PageCount}. Identify pages with highest visuals for critical decisions and ensure measures exist for approval workflows.";

        return new FaqSection
        {
            Number = 12,
            Title = "Decision Support",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "Which outputs support decisions vs information only?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.Medium
                }
            }
        };
    }

    private static FaqSection BuildSuccessCriteria(HealthScore health, DescriptionCoverage coverage, UnusedSummary unused)
    {
        var answer = $"Targets: Health > 80, Coverage > 90%, Unused objects < 20%, Payback < 6 months.";

        return new FaqSection
        {
            Number = 13,
            Title = "Success Criteria & Progress Tracking",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "What does good look like and how is it measured?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.Medium
                }
            }
        };
    }

    private static FaqSection BuildRiskOfInactionSection(RiskOfInaction roi)
    {
        var answer = string.Join(Environment.NewLine, roi.Horizons.Select(h =>
            $"- {h.Name}: Expected loss ${h.ExpectedLoss:N0} ({string.Join("; ", h.Risks.Select(r => $"{r.Risk}=${r.ExpectedLoss:N0}"))})"));

        return new FaqSection
        {
            Number = 14,
            Title = "Risk of Inaction",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "What happens if we do nothing?",
                    Answer = answer,
                    Confidence = ConfidenceLevel.Medium
                }
            }
        };
    }

    private static FaqSection BuildBusinessCaseSection(BusinessCaseModel businessCase)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Investment Required:");
        foreach (var item in businessCase.Investment.LineItems)
        {
            sb.AppendLine($"- {item.Recommendation}: {item.LaborHours:F1}h @ ${item.HourlyRate}/h, Total ${item.Total:N0}");
        }
        sb.AppendLine($"Total Investment: ${businessCase.Investment.TotalCost:N0}");
        sb.AppendLine($"Annual Savings: ${businessCase.Savings.TotalAnnualSavings:N0}");
        sb.AppendLine($"Payback: {businessCase.Roi.PaybackPeriodMonths:F1} months, Year1 ROI: {businessCase.Roi.Year1RoiPercent:F1}%, 3-year NPV: ${businessCase.Roi.ThreeYearNpv:N0}");

        return new FaqSection
        {
            Number = 15,
            Title = "Business Case Summary",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "What is the financial justification?",
                    Answer = sb.ToString(),
                    Confidence = ConfidenceLevel.High
                }
            }
        };
    }

    private static FaqSection BuildDomainCompliance(AnalysisContext context)
    {
        var compliance = context.GetData<ComplianceAssessment>("complianceAssessment");
        var status = compliance == null || compliance.Regulations.Count == 0
            ? "No domain-specific compliance detected."
            : $"{compliance.Regulations.Count} compliance requirements assessed.";

        return new FaqSection
        {
            Number = 16,
            Title = "Domain-Specific Compliance",
            Questions = new List<FaqQuestion>
            {
                new()
                {
                    Question = "Compliance posture",
                    Answer = status,
                    Confidence = compliance == null ? ConfidenceLevel.Low : ConfidenceLevel.Medium
                }
            }
        };
    }
}

