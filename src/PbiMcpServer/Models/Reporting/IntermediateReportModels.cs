using System;
using System.Collections.Generic;

namespace PbiMcpServer.Models.Reporting;

/// <summary>
/// Aggregated data for intermediate HTML report generation.
/// </summary>
public class IntermediateReportData
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public int? WebinarNumber { get; set; }
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;

    public ModelMetadataSummary ModelSummary { get; set; } = new();
    public ComplianceMetricsSummary Compliance { get; set; } = new();
    public EffortSummary Effort { get; set; } = new();
    public List<TimelineEvent> Timeline { get; set; } = new();
    public DescriptionCoverageSummary DescriptionCoverage { get; set; } = new();
}

public class ModelMetadataSummary
{
    public string ModelName { get; set; } = string.Empty;
    public int TableCount { get; set; }
    public int ColumnCount { get; set; }
    public int MeasureCount { get; set; }
    public int RelationshipCount { get; set; }
    public List<ModelTableSummary> Tables { get; set; } = new();
    public List<ModelRelationshipSummary> Relationships { get; set; } = new();
}

public class ModelTableSummary
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty; // Fact | Dimension | Staging
    public int ColumnCount { get; set; }
    public int RowCount { get; set; }
    public string Description { get; set; } = string.Empty;
    public List<ModelColumnSummary> Columns { get; set; } = new();
}

public class ModelColumnSummary
{
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public bool IsKey { get; set; }
    public bool IsForeignKey { get; set; }
    public string Description { get; set; } = string.Empty;
}

public class ModelRelationshipSummary
{
    public string FromTable { get; set; } = string.Empty;
    public string FromColumn { get; set; } = string.Empty;
    public string ToTable { get; set; } = string.Empty;
    public string ToColumn { get; set; } = string.Empty;
    public string Cardinality { get; set; } = string.Empty; // ManyToOne, OneToOne, etc.
    public string CrossFilter { get; set; } = string.Empty; // Single, Both
}

public class ComplianceMetricsSummary
{
    public int OverallScore { get; set; }
    public int TargetScore { get; set; }
    public int RulesPassed { get; set; }
    public int RulesFailed { get; set; }
    public int RulesTotal { get; set; }
    public Dictionary<string, ComplianceCategorySummary> RulesByCategory { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ComplianceIssue> CriticalIssues { get; set; } = new();
    public List<ComplianceTimelineItem> ComplianceTimeline { get; set; } = new();
}

public class ComplianceCategorySummary
{
    public int Passed { get; set; }
    public int Failed { get; set; }
    public int Total { get; set; }
}

public class ComplianceIssue
{
    public string RuleId { get; set; } = string.Empty;
    public string RuleName { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty; // Critical | High | Medium | Low
    public string Status { get; set; } = string.Empty;   // FAIL | WARN | PASS
    public string Description { get; set; } = string.Empty;
}

public class ComplianceTimelineItem
{
    public int Webinar { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Score { get; set; } = string.Empty; // Use string to allow "N/A"
}

public class EffortSummary
{
    public EffortPhase CurrentWebinar { get; set; } = new();
    public EffortCumulative Cumulative { get; set; } = new();
    public List<EffortBreakdownItem> BreakdownByTask { get; set; } = new();
    public EffortProjections Projections { get; set; } = new();
}

public class EffortPhase
{
    public int Number { get; set; }
    public double ManualEquivalentHours { get; set; }
    public double AutomatedHours { get; set; }
    public double HoursSaved { get; set; }
    public double CostSaved { get; set; }
    public double EfficiencyRatio { get; set; }
}

public class EffortCumulative
{
    public double TotalHoursSaved { get; set; }
    public double TotalCostSaved { get; set; }
    public double NetRoi { get; set; }
    public double RoiPercentage { get; set; }
}

public class EffortBreakdownItem
{
    public string Task { get; set; } = string.Empty;
    public double ManualHours { get; set; }
    public double AutomatedHours { get; set; }
    public double HoursSaved { get; set; }
    public double CostSaved { get; set; }
}

public class EffortProjections
{
    public EffortProjection SixMonth { get; set; } = new();
    public EffortProjection TwelveMonth { get; set; } = new();
}

public class EffortProjection
{
    public double EstimatedSavings { get; set; }
    public double EstimatedRoi { get; set; }
}

public class TimelineEvent
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Completed { get; set; }
    public string Status { get; set; } = string.Empty;
    public string Tag { get; set; } = string.Empty; // e.g., WEBINAR#003
}

public class DescriptionCoverageSummary
{
    public int TablesDocumented { get; set; }
    public int ColumnsDocumented { get; set; }
    public int MeasuresDocumented { get; set; }
    public int TotalObjects { get; set; }
    public double CoveragePercent { get; set; }
}
