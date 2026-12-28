using System;
using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Faq;

/// <summary>
/// Root FAQ document generated from autodoc analysis.
/// </summary>
public class AutodocFaq
{
    public string ModelName { get; set; } = string.Empty;
    public string ModelId { get; set; } = string.Empty;
    public DateTime GeneratedAt { get; set; } = DateTime.UtcNow;
    public string AnalysisScope { get; set; } = string.Empty;
    public string OneLineSummary { get; set; } = string.Empty;
    public HealthScore? Health { get; set; }
    public BusinessCase? BusinessCase { get; set; }
    public StakeholderImpactMatrix? StakeholderImpact { get; set; }
    public RiskOfInaction? RiskOfInaction { get; set; }
    public List<FaqSection> Sections { get; set; } = new();
}

/// <summary>
/// FAQ section (e.g., Scope & Coverage, Prioritization).
/// </summary>
public class FaqSection
{
    public int Number { get; set; }
    public string Title { get; set; } = string.Empty;
    public List<FaqQuestion> Questions { get; set; } = new();
}

/// <summary>
/// Individual question and answer pair.
/// </summary>
public class FaqQuestion
{
    public string Question { get; set; } = string.Empty;
    public string Answer { get; set; } = string.Empty;
    public List<string> SupportingData { get; set; } = new();
    public ConfidenceLevel Confidence { get; set; } = ConfidenceLevel.Unknown;
}

public enum ConfidenceLevel
{
    Unknown = 0,
    Low = 1,
    Medium = 2,
    High = 3
}

