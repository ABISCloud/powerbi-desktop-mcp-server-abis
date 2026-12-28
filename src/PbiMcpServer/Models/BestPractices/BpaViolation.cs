namespace PbiMcpServer.Models.BestPractices;

/// <summary>
/// A single violation of a Microsoft BPA rule found in the model.
/// </summary>
public sealed class BpaViolation
{
    public string RuleId { get; init; } = string.Empty;
    public string RuleName { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public int Severity { get; init; }
    public string ObjectType { get; init; } = string.Empty;
    public string ObjectName { get; init; } = string.Empty;
    public string? Description { get; init; }
}

/// <summary>
/// Full result of a model-level BPA evaluation.
/// </summary>
public sealed class BpaEvaluationResult
{
    /// <summary>Numeric quality score 0–100 computed from violations and their severities.</summary>
    public int QualityScore { get; init; }

    /// <summary>Letter grade derived from QualityScore.</summary>
    public string Grade { get; init; } = string.Empty;

    public int TotalViolations { get; init; }
    public int RulesEvaluated { get; init; }
    public int RulesSkipped { get; init; }

    public IReadOnlyList<BpaViolation> Violations { get; init; } = Array.Empty<BpaViolation>();

    /// <summary>Violations grouped by BPA category for easy navigation.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<BpaViolation>> ViolationsByCategory { get; init; }
        = new Dictionary<string, IReadOnlyList<BpaViolation>>();

    /// <summary>Rules that were skipped because they require VertiPaq annotation data.</summary>
    public IReadOnlyList<string> SkippedRuleIds { get; init; } = Array.Empty<string>();
}
