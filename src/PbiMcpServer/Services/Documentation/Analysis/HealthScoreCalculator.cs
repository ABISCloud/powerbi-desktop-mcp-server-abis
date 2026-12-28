using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Models.Documentation.Faq;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation.Analysis;

/// <summary>
/// Builds a composite health score (0-100) from autodoc analysis artifacts.
/// </summary>
public class HealthScoreCalculator
{
    private const decimal DocumentationWeight = 0.15m;
    private const decimal UtilizationWeight = 0.20m;
    private const decimal RelationshipWeight = 0.15m;
    private const decimal MeasureWeight = 0.15m;
    private const decimal DesignWeight = 0.15m;
    private const decimal ComplianceWeight = 0.10m;
    private const decimal BestPracticesWeight = 0.10m;

    public HealthScore Calculate(AnalysisContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));

        var coverage = context.GetData<DescriptionCoverage>("descriptionCoverage")
            ?? throw new InvalidOperationException("Description coverage not available. Run autodoc before generating FAQ.");
        var tables = context.GetData<List<TableAnalysis>>("tables")
            ?? throw new InvalidOperationException("Table analysis missing. Run autodoc before generating FAQ.");
        var measures = context.GetData<List<Measure>>("measures")
            ?? throw new InvalidOperationException("Measure analysis missing. Run autodoc before generating FAQ.");
        var relationships = context.GetData<List<Relationship>>("relationships")
            ?? throw new InvalidOperationException("Relationship analysis missing. Run autodoc before generating FAQ.");
        var unusedSummary = context.GetData<UnusedSummary>("unusedSummary")
            ?? throw new InvalidOperationException("Unused summary missing. Run unused analysis before generating FAQ.");
        var reportAnalysis = context.GetData<ReportPageAnalysisResult>("reportPageAnalysis")
            ?? throw new InvalidOperationException("Report analysis missing. Open report in ABIS Desktop and re-run autodoc.");
        var riskAssessment = context.GetData<RiskAssessment>("riskAssessment")
            ?? throw new InvalidOperationException("Risk assessment missing. Re-run autodoc to generate risk data.");
        var compliance = context.GetData<ComplianceAssessment>("complianceAssessment")
            ?? new ComplianceAssessment();
        var bpaSummary = context.GetData<BpaSummary>("bpaSummary")
            ?? new BpaSummary();

        var componentScores = new Dictionary<string, ComponentScore>
        {
            ["documentation"] = BuildDocumentationScore(coverage),
            ["utilization"] = BuildUtilizationScore(tables, measures, unusedSummary),
            ["relationships"] = BuildRelationshipScore(relationships, riskAssessment),
            ["measures"] = BuildMeasureScore(measures, reportAnalysis),
            ["design"] = BuildDesignScore(reportAnalysis),
            ["compliance"] = BuildComplianceScore(compliance),
            ["bestPractices"] = BuildBestPracticesScore(bpaSummary)
        };

        var availableComponents = componentScores.Values.Where(c => c.Available && c.Weight > 0).ToList();
        if (!availableComponents.Any())
        {
            throw new InvalidOperationException("No health components were available to compute a health score.");
        }

        var totalWeight = availableComponents.Sum(c => c.Weight);
        var totalContribution = availableComponents.Sum(c => c.Contribution);
        // Contribution is already weighted (score * weight / 100), so normalize by totalWeight and multiply by 100 to get 0-100 score
        var overall = totalWeight <= 0 ? 0 : (int)Math.Round(totalContribution / totalWeight * 100m, MidpointRounding.AwayFromZero);

        var health = new HealthScore
        {
            OverallScore = Math.Clamp(overall, 0, 100),
            Recommendation = DeriveRecommendation(overall, unusedSummary, measures.Count, reportAnalysis),
            Components = componentScores
        };

        PopulateTopRisks(health, coverage, unusedSummary, reportAnalysis, riskAssessment);
        PopulateTopQuickWins(health, coverage, unusedSummary, reportAnalysis);

        return health;
    }

    private static ComponentScore BuildDocumentationScore(DescriptionCoverage coverage)
    {
        return new ComponentScore
        {
            Name = "Documentation Coverage",
            Score = (decimal)coverage.OverallPercentage,
            Weight = DocumentationWeight,
            Contribution = (decimal)coverage.OverallPercentage * DocumentationWeight / 100m,
            Rationale = $"Overall metadata coverage is {coverage.OverallPercentage:F1}%."
        };
    }

    private static ComponentScore BuildUtilizationScore(
        List<TableAnalysis> tables,
        List<Measure> measures,
        UnusedSummary unusedSummary)
    {
        var totalObjects = tables.Count + tables.Sum(t => t.ColumnCount) + measures.Count;
        if (totalObjects == 0)
        {
            throw new InvalidOperationException("Cannot compute utilization. Model has no tables, columns, or measures.");
        }

        var unusedObjects = unusedSummary.UnusedTables + unusedSummary.UnusedColumns + unusedSummary.UnusedMeasures;
        var utilizationScore = Math.Max(0, 100m - (unusedObjects * 100m / totalObjects));

        return new ComponentScore
        {
            Name = "Object Utilization",
            Score = decimal.Round(utilizationScore, 1),
            Weight = UtilizationWeight,
            Contribution = utilizationScore * UtilizationWeight / 100m,
            Rationale = $"{unusedObjects} of {totalObjects} objects are unused."
        };
    }

    private static ComponentScore BuildRelationshipScore(
        List<Relationship> relationships,
        RiskAssessment riskAssessment)
    {
        var mismatchCount = riskAssessment.DataTypeMismatches.Count;
        var score = Math.Max(0, 100m - mismatchCount * 5m);

        return new ComponentScore
        {
            Name = "Relationship Quality",
            Score = score,
            Weight = RelationshipWeight,
            Contribution = score * RelationshipWeight / 100m,
            Rationale = mismatchCount == 0
                ? "No relationship data type mismatches detected."
                : $"{mismatchCount} relationships with data type mismatches."
        };
    }

    private static ComponentScore BuildMeasureScore(
        List<Measure> measures,
        ReportPageAnalysisResult reportAnalysis)
    {
        var totalMeasures = measures.Count;
        if (totalMeasures == 0)
        {
            return new ComponentScore
            {
                Name = "Measure Efficiency",
                Score = 0,
                Weight = MeasureWeight,
                Contribution = 0,
                Rationale = "No measures defined in the model.",
                Available = false
            };
        }

        var usedMeasures = reportAnalysis.Summary.MeasuresUsed;
        var score = Math.Max(0, Math.Min(100m, (decimal)usedMeasures / totalMeasures * 100m));

        return new ComponentScore
        {
            Name = "Measure Efficiency",
            Score = decimal.Round(score, 1),
            Weight = MeasureWeight,
            Contribution = score * MeasureWeight / 100m,
            Rationale = $"{usedMeasures} of {totalMeasures} measures are used in visuals."
        };
    }

    private static ComponentScore BuildDesignScore(ReportPageAnalysisResult reportAnalysis)
    {
        // Use CanvasAnalysis overall score if available, or calculate average from page scores
        var designScore = 0m;
        string rationale;
        
        if (reportAnalysis.CanvasAnalysis?.IsAvailable == true && reportAnalysis.CanvasAnalysis.PageDetails.Any())
        {
            // Calculate average design score from all pages
            var pageScores = reportAnalysis.CanvasAnalysis.PageDetails.Select(p => p.DesignScore).ToList();
            designScore = pageScores.Any() ? (decimal)pageScores.Average() : 0m;
            
            var totalOverlaps = reportAnalysis.CanvasAnalysis.TotalOverlaps;
            rationale = $"Average page design score: {designScore:F1}/100 across {pageScores.Count} pages. Total overlaps: {totalOverlaps}.";
        }
        else
        {
            rationale = "Canvas design analysis not available. Requires ABIS TOON report data.";
        }

        return new ComponentScore
        {
            Name = "Report Design",
            Score = decimal.Round(designScore, 1),
            Weight = DesignWeight,
            Contribution = designScore * DesignWeight / 100m,
            Rationale = rationale,
            Available = reportAnalysis.CanvasAnalysis?.IsAvailable == true
        };
    }

    private static ComponentScore BuildComplianceScore(ComplianceAssessment compliance)
    {
        if (compliance.Regulations.Count == 0)
        {
            return new ComponentScore
            {
                Name = "Compliance",
                Score = 0,
                Weight = ComplianceWeight,
                Contribution = 0,
                Rationale = "No compliance regulations were assessed.",
                Available = false
            };
        }

        var total = compliance.Regulations.Count;
        var signalsDetected = compliance.Regulations.Values.Count(r => r.Status == ComplianceReadiness.SignalsDetected);
        var score = Math.Max(0, Math.Min(100m, signalsDetected * 100m / total));

        return new ComponentScore
        {
            Name = "Compliance",
            Score = decimal.Round(score, 1),
            Weight = ComplianceWeight,
            Contribution = score * ComplianceWeight / 100m,
            Rationale = $"{signalsDetected} of {total} compliance requirements have signals detected; formal validation required."
        };
    }

    private static ComponentScore BuildBestPracticesScore(BpaSummary summary)
    {
        var issuePenalty = summary.IssuesFound * 2m;
        var score = Math.Max(0, 100m - issuePenalty);

        return new ComponentScore
        {
            Name = "Best Practices",
            Score = decimal.Round(score, 1),
            Weight = BestPracticesWeight,
            Contribution = score * BestPracticesWeight / 100m,
            Rationale = summary.IssuesFound == 0
                ? "No best practice issues detected in sampled table."
                : $"{summary.IssuesFound} best practice issues detected."
        };
    }

    private static StrategicRecommendation DeriveRecommendation(
        int overallScore,
        UnusedSummary unusedSummary,
        int measureCount,
        ReportPageAnalysisResult reportAnalysis)
    {
        var unusedObjects = unusedSummary.UnusedColumns + unusedSummary.UnusedMeasures + unusedSummary.UnusedTables;
        var usedObjects = reportAnalysis.Summary.ColumnsUsed + reportAnalysis.Summary.MeasuresUsed + reportAnalysis.Summary.TablesUsed;
        var unusedRatio = (usedObjects + unusedObjects) == 0 ? 1m : (decimal)unusedObjects / (usedObjects + unusedObjects);
        var criticalIssues = reportAnalysis.DesignAnalysis?.Issues.Count(i => string.Equals(i.Severity, "High", StringComparison.OrdinalIgnoreCase)) ?? 0;

        if (overallScore >= 80) return StrategicRecommendation.Maintain;
        if (overallScore >= 60 && unusedRatio < 0.30m) return StrategicRecommendation.Optimize;
        if (overallScore >= 40 || criticalIssues > 0 || measureCount == 0) return StrategicRecommendation.Redesign;
        return StrategicRecommendation.Sunset;
    }

    private static void PopulateTopRisks(
        HealthScore health,
        DescriptionCoverage coverage,
        UnusedSummary unusedSummary,
        ReportPageAnalysisResult reportAnalysis,
        RiskAssessment riskAssessment)
    {
        var risks = new List<RiskWithImpact>();

        if (coverage.OverallPercentage < 50)
        {
            risks.Add(new RiskWithImpact
            {
                Title = "Documentation gap",
                Description = $"Metadata coverage is {coverage.OverallPercentage:F1}%.",
                EstimatedDollarImpact = 45000,
                Severity = "High",
                MitigationAction = "Write generated descriptions to model."
            });
        }

        var totalUnused = unusedSummary.UnusedColumns + unusedSummary.UnusedMeasures + unusedSummary.UnusedTables;
        if (totalUnused > 0)
        {
            risks.Add(new RiskWithImpact
            {
                Title = "Unused objects",
                Description = $"{totalUnused} unused objects increase model size and maintenance effort.",
                EstimatedDollarImpact = 15600,
                Severity = "High",
                MitigationAction = "Run unused validation and hide/remove unused objects."
            });
        }

        if (reportAnalysis.Summary.MaxVisualsOnPage > 20)
        {
            risks.Add(new RiskWithImpact
            {
                Title = "Overloaded report page",
                Description = $"Page with {reportAnalysis.Summary.MaxVisualsOnPage} visuals hurts usability.",
                EstimatedDollarImpact = 7800,
                Severity = "Medium",
                MitigationAction = "Split overloaded pages and add navigation."
            });
        }

        foreach (var risk in riskAssessment.PerformanceRisks.Take(3))
        {
            risks.Add(new RiskWithImpact
            {
                Title = $"Performance risk: {risk.RiskType}",
                Description = risk.Description,
                EstimatedDollarImpact = 5000,
                Severity = risk.Severity
            });
        }

        health.TopRisks = risks.Take(3).ToList();
    }

    private static void PopulateTopQuickWins(
        HealthScore health,
        DescriptionCoverage coverage,
        UnusedSummary unusedSummary,
        ReportPageAnalysisResult reportAnalysis)
    {
        var quickWins = new List<QuickWinWithRoi>();

        if (coverage.TablesMissingDescriptions.Count + coverage.ColumnsMissingDescriptions.Count + coverage.MeasuresMissingDescriptions.Count > 0)
        {
            quickWins.Add(new QuickWinWithRoi
            {
                Action = "Write generated descriptions",
                Impact = "Improve metadata coverage and onboarding",
                EstimatedEffort = TimeSpan.FromHours(2),
                EstimatedRoiPercent = 780,
                Owner = "Developer"
            });
        }

        var totalUnused = unusedSummary.UnusedColumns + unusedSummary.UnusedMeasures + unusedSummary.UnusedTables;
        if (totalUnused > 0)
        {
            quickWins.Add(new QuickWinWithRoi
            {
                Action = "Hide unused objects",
                Impact = "Reduce model noise and size",
                EstimatedEffort = TimeSpan.FromHours(3),
                EstimatedRoiPercent = 196,
                Owner = "Developer"
            });
        }

        if (reportAnalysis.Summary.MeasuresUsed < reportAnalysis.Summary.MeasuresUsed + unusedSummary.UnusedMeasures)
        {
            quickWins.Add(new QuickWinWithRoi
            {
                Action = "Organize measures into display folders",
                Impact = "Improve measure discoverability",
                EstimatedEffort = TimeSpan.FromMinutes(30),
                EstimatedRoiPercent = 150,
                Owner = "Developer"
            });
        }

        health.TopQuickWins = quickWins.Take(3).ToList();
    }
}

