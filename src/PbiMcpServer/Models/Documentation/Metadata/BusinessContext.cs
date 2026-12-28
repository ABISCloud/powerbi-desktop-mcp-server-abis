using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Metadata;

/// <summary>
/// Business context extracted from ABIS workspace slice for enriching descriptions
/// with domain knowledge and stakeholder perspectives.
/// </summary>
public class BusinessContext
{
    /// <summary>
    /// Business domain or functional area (e.g., "pharmaceutical quality control", "sales operations").
    /// </summary>
    public string Domain { get; set; } = string.Empty;
    
    /// <summary>
    /// Stakeholders or user roles who use this entity (e.g., "quality managers", "lab supervisors").
    /// </summary>
    public List<string> Stakeholders { get; set; } = new();
    
    /// <summary>
    /// Business purpose or value proposition of this entity.
    /// </summary>
    public string Purpose { get; set; } = string.Empty;
    
    /// <summary>
    /// Decision impact level (e.g., "operational", "tactical", "strategic").
    /// </summary>
    public string DecisionImpact { get; set; } = string.Empty;

    /// <summary>
    /// Stakeholder perspectives captured from ABIS analysis context.
    /// </summary>
    public List<StakeholderPerspective> Perspectives { get; set; } = new();

    /// <summary>
    /// Table classifications (Fact, Dimension, Calculated, Reference).
    /// </summary>
    public Dictionary<string, string> TableClassifications { get; set; } = new();

    /// <summary>
    /// Table-specific business descriptions derived from stakeholder perspectives.
    /// </summary>
    public Dictionary<string, string> TableDescriptions { get; set; } = new();

    /// <summary>
    /// Optional compliance context (e.g., GxP vs Non-GxP).
    /// </summary>
    public string? ComplianceContext { get; set; }

    /// <summary>
    /// Optional row count and size metrics from compression summary.
    /// </summary>
    public long? RowCount { get; set; }
    public double? SizeMb { get; set; }

    /// <summary>
    /// Maintainability score per table/measure from code quality analysis.
    /// </summary>
    public Dictionary<string, double> MaintainabilityScores { get; set; } = new();

    /// <summary>
    /// Maintainability level per table/measure (High/Medium/Low).
    /// </summary>
    public Dictionary<string, string> QualityLevels { get; set; } = new();
    
    /// <summary>
    /// Whether business context is available (not just inferred from patterns).
    /// </summary>
    public bool IsAvailable { get; set; }
}

/// <summary>
/// Rich stakeholder perspective data extracted from AnalysisContext.
/// </summary>
public class StakeholderPerspective
{
    public string Role { get; set; } = string.Empty;
    public string? RoleFocus { get; set; }
    public List<string> KeyDataFocus { get; set; } = new();
    public List<string> DecisionCapabilities { get; set; } = new();
    public List<string> UnmetNeeds { get; set; } = new();
    public List<string> ProposedEnhancements { get; set; } = new();
}

