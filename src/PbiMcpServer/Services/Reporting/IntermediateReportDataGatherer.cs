using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Reporting;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Reporting;

namespace PbiMcpServer.Services.Reporting;

/// <summary>
/// Aggregates model, compliance, and effort data for intermediate HTML reports.
/// </summary>
public class IntermediateReportDataGatherer
{
    private const double HourlyRate = 125.0; // €125/hour baseline used elsewhere
    private readonly TomMetadataProvider _metadataProvider;
    private readonly CurrentWorkspaceService _workspaceService;

    public IntermediateReportDataGatherer(
        TomMetadataProvider metadataProvider,
        CurrentWorkspaceService workspaceService)
    {
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));
        _workspaceService = workspaceService ?? throw new ArgumentNullException(nameof(workspaceService));
    }

    public virtual async Task<IntermediateReportData> GatherAsync(
        string title,
        string subtitle,
        int? webinarNumber,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var workspace = _workspaceService.GetRequiredCachedContext();
        var metadata = _metadataProvider.GetModelMetadata();

        var modelSummary = BuildModelSummary(metadata);
        var coverage = BuildDescriptionCoverage(metadata, modelSummary);
        var compliance = BuildComplianceSummary(coverage);
        var effort = BuildEffortSummary(modelSummary, coverage, webinarNumber);
        var timeline = BuildTimeline(webinarNumber, compliance);

        var data = new IntermediateReportData
        {
            Title = title,
            Subtitle = subtitle,
            WebinarNumber = webinarNumber,
            GeneratedAt = DateTime.UtcNow,
            ModelSummary = modelSummary,
            DescriptionCoverage = coverage,
            Compliance = compliance,
            Effort = effort,
            Timeline = timeline
        };

        // Simulate async boundary
        await Task.CompletedTask;
        return data;
    }

    private static ModelMetadataSummary BuildModelSummary(ModelMetadata metadata)
    {
        var relationships = metadata.Relationships ?? new List<RelationshipMetadata>();
        var tables = metadata.Tables ?? new List<TableMetadata>();

        var summary = new ModelMetadataSummary
        {
            ModelName = metadata.Name,
            TableCount = tables.Count,
            RelationshipCount = relationships.Count
        };

        foreach (var table in tables)
        {
            var columns = table.Columns ?? new List<ColumnMetadata>();
            var measures = table.Measures ?? new List<MeasureMetadata>();

            var tableSummary = new ModelTableSummary
            {
                Name = table.Name,
                Type = InferTableType(table.Name),
                ColumnCount = columns.Count + measures.Count,
                RowCount = 0, // TOM metadata does not expose row count here; keep 0
                Description = table.Description ?? string.Empty,
                Columns = columns.Select(c => new ModelColumnSummary
                {
                    Name = c.Name,
                    DataType = c.DataType,
                    IsKey = c.IsKey,
                    IsForeignKey = false, // Not available in metadata contract; default false
                    Description = c.Description ?? string.Empty
                }).ToList()
            };

            summary.Tables.Add(tableSummary);
            summary.ColumnCount += columns.Count;
            summary.MeasureCount += measures.Count;
        }

        summary.Relationships = relationships.Select(r => new ModelRelationshipSummary
        {
            FromTable = r.FromTable ?? string.Empty,
            FromColumn = r.FromColumn ?? string.Empty,
            ToTable = r.ToTable ?? string.Empty,
            ToColumn = r.ToColumn ?? string.Empty,
            Cardinality = r.IsActive ? "ManyToOne" : "Inactive",
            CrossFilter = r.CrossFilterDirection ?? string.Empty
        }).ToList();

        return summary;
    }

    private static DescriptionCoverageSummary BuildDescriptionCoverage(ModelMetadata metadata, ModelMetadataSummary modelSummary)
    {
        var tables = metadata.Tables ?? new List<TableMetadata>();
        var describedTables = tables.Count(t => !string.IsNullOrWhiteSpace(t.Description));
        var describedColumns = tables.SelectMany(t => t.Columns ?? Enumerable.Empty<ColumnMetadata>())
            .Count(c => !string.IsNullOrWhiteSpace(c.Description));
        var describedMeasures = tables.SelectMany(t => t.Measures ?? Enumerable.Empty<MeasureMetadata>())
            .Count(m => !string.IsNullOrWhiteSpace(m.Description));

        var totalObjects = modelSummary.TableCount + modelSummary.ColumnCount + modelSummary.MeasureCount;
        var documentedObjects = describedTables + describedColumns + describedMeasures;
        var coveragePercent = totalObjects == 0 ? 0 : (double)documentedObjects / totalObjects * 100.0;

        return new DescriptionCoverageSummary
        {
            TablesDocumented = describedTables,
            ColumnsDocumented = describedColumns,
            MeasuresDocumented = describedMeasures,
            TotalObjects = totalObjects,
            CoveragePercent = Math.Round(coveragePercent, 2)
        };
    }

    private static ComplianceMetricsSummary BuildComplianceSummary(DescriptionCoverageSummary coverage)
    {
        // Lightweight proxy: use description coverage as primary compliance signal.
        var score = (int)Math.Round(coverage.CoveragePercent);
        var target = 98;

        return new ComplianceMetricsSummary
        {
            OverallScore = score,
            TargetScore = target,
            RulesPassed = score >= target ? 1 : 0,
            RulesFailed = score >= target ? 0 : 1,
            RulesTotal = 1,
            RulesByCategory = new Dictionary<string, ComplianceCategorySummary>(StringComparer.OrdinalIgnoreCase)
            {
                ["Metadata Coverage"] = new ComplianceCategorySummary
                {
                    Passed = score >= target ? 1 : 0,
                    Failed = score >= target ? 0 : 1,
                    Total = 1
                }
            },
            CriticalIssues = score >= target
                ? new List<ComplianceIssue>()
                : new List<ComplianceIssue>
                {
                    new()
                    {
                        RuleId = "DOC_001",
                        RuleName = "Metadata Coverage",
                        Severity = "Critical",
                        Status = "FAIL",
                        Description = "Descriptions missing for some tables/columns/measures."
                    }
                },
            ComplianceTimeline = new List<ComplianceTimelineItem>()
        };
    }

    private static EffortSummary BuildEffortSummary(ModelMetadataSummary model, DescriptionCoverageSummary coverage, int? webinarNumber)
    {
        var totalObjects = Math.Max(1, coverage.TotalObjects);
        var manualHours = totalObjects * 0.15; // 9 minutes per object
        var automatedHours = manualHours * 0.2; // assume 80% faster
        var hoursSaved = manualHours - automatedHours;
        var costSaved = hoursSaved * HourlyRate;
        var efficiency = automatedHours > 0 ? manualHours / automatedHours : 0;

        return new EffortSummary
        {
            CurrentWebinar = new EffortPhase
            {
                Number = webinarNumber ?? 0,
                ManualEquivalentHours = Math.Round(manualHours, 2),
                AutomatedHours = Math.Round(automatedHours, 2),
                HoursSaved = Math.Round(hoursSaved, 2),
                CostSaved = Math.Round(costSaved, 2),
                EfficiencyRatio = Math.Round(efficiency, 2)
            },
            Cumulative = new EffortCumulative
            {
                TotalHoursSaved = Math.Round(hoursSaved, 2),
                TotalCostSaved = Math.Round(costSaved, 2),
                NetRoi = Math.Round(costSaved, 2),
                RoiPercentage = Math.Round(costSaved == 0 ? 0 : (costSaved / Math.Max(1, automatedHours * HourlyRate)) * 100.0, 2)
            },
            BreakdownByTask = new List<EffortBreakdownItem>
            {
                new()
                {
                    Task = "Generate Descriptions",
                    ManualHours = Math.Round(manualHours, 2),
                    AutomatedHours = Math.Round(automatedHours, 2),
                    HoursSaved = Math.Round(hoursSaved, 2),
                    CostSaved = Math.Round(costSaved, 2)
                }
            },
            Projections = new EffortProjections
            {
                SixMonth = new EffortProjection
                {
                    EstimatedSavings = Math.Round(costSaved * 1.6, 2),
                    EstimatedRoi = Math.Round(efficiency, 2)
                },
                TwelveMonth = new EffortProjection
                {
                    EstimatedSavings = Math.Round(costSaved * 2.4, 2),
                    EstimatedRoi = Math.Round(efficiency * 1.2, 2)
                }
            }
        };
    }

    private static List<TimelineEvent> BuildTimeline(int? webinarNumber, ComplianceMetricsSummary compliance)
    {
        var events = new List<TimelineEvent>();

        if (webinarNumber.HasValue)
        {
            events.Add(new TimelineEvent
            {
                Title = $"WEBINAR#{webinarNumber:000}",
                Description = compliance.OverallScore >= compliance.TargetScore
                    ? "Metadata coverage compliant"
                    : "Metadata coverage improving",
                Completed = true,
                Status = compliance.OverallScore >= compliance.TargetScore ? "✅ COMPLETE" : "⚠️ IN PROGRESS",
                Tag = $"WEBINAR#{webinarNumber:000}"
            });
        }

        return events;
    }

    private static string InferTableType(string tableName)
    {
        var name = tableName.ToLowerInvariant();
        if (name.Contains("fact")) return "Fact";
        if (name.Contains("dim")) return "Dimension";
        if (name.Contains("stg") || name.Contains("stage")) return "Staging";
        return "Unknown";
    }
}
