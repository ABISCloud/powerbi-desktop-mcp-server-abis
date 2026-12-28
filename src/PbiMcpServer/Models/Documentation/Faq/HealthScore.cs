using System;
using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Faq;

public class HealthScore
{
    /// <summary>
    /// Overall composite score 0-100.
    /// </summary>
    public int OverallScore { get; set; }

    public StrategicRecommendation Recommendation { get; set; } = StrategicRecommendation.Maintain;

    public Dictionary<string, ComponentScore> Components { get; set; } = new();

    public List<RiskWithImpact> TopRisks { get; set; } = new();

    public List<QuickWinWithRoi> TopQuickWins { get; set; } = new();
}

public class ComponentScore
{
    public string Name { get; set; } = string.Empty;
    public decimal Score { get; set; }
    public decimal Weight { get; set; }
    public decimal Contribution { get; set; }
    public string? Rationale { get; set; }
    public bool Available { get; set; } = true;
}

public class RiskWithImpact
{
    public string Title { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal EstimatedDollarImpact { get; set; }
    public string Severity { get; set; } = "Medium";
    public string? MitigationAction { get; set; }
}

public class QuickWinWithRoi
{
    public string Action { get; set; } = string.Empty;
    public string Impact { get; set; } = string.Empty;
    public TimeSpan EstimatedEffort { get; set; }
    public decimal EstimatedRoiPercent { get; set; }
    public string? Owner { get; set; }
}

public enum StrategicRecommendation
{
    Maintain,
    Optimize,
    Redesign,
    Sunset
}

