using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Faq;

public class StakeholderImpactMatrix
{
    public List<StakeholderImpactRow> Impacts { get; set; } = new();
}

public class StakeholderImpactRow
{
    public string Finding { get; set; } = string.Empty;
    public ImpactLevel ExecutiveImpact { get; set; } = ImpactLevel.None;
    public ImpactLevel DeveloperImpact { get; set; } = ImpactLevel.None;
    public ImpactLevel UserImpact { get; set; } = ImpactLevel.None;
    public ImpactLevel ComplianceImpact { get; set; } = ImpactLevel.None;
    public string RecommendedOwner { get; set; } = string.Empty;
}

public enum ImpactLevel
{
    None,
    Low,
    Medium,
    High,
    Critical
}

