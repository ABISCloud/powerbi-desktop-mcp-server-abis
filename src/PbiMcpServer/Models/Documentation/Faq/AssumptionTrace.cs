using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Faq;

/// <summary>
/// Tracks the derivation path for a calculated value, providing full transparency
/// on how assumptions were made and what data drove them.
/// </summary>
public class AssumptionTrace
{
    /// <summary>
    /// Human-readable name of the assumption (e.g., "Performance Impact").
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The formula used in plain English (e.g., "Estimated users × Wait time × Hourly value").
    /// </summary>
    public string Formula { get; set; } = string.Empty;

    /// <summary>
    /// The actual calculation expression (e.g., "10 users × 0.5 hrs/week × $50/hr × 4 weeks").
    /// </summary>
    public string Calculation { get; set; } = string.Empty;

    /// <summary>
    /// Input variables used in the calculation with their sources.
    /// </summary>
    public List<AssumptionInput> Inputs { get; set; } = new();

    /// <summary>
    /// The resulting value from this assumption.
    /// </summary>
    public decimal ResultValue { get; set; }

    /// <summary>
    /// Confidence level in this assumption (Low/Medium/High).
    /// </summary>
    public string Confidence { get; set; } = "Medium";

    /// <summary>
    /// Why this assumption was made this way.
    /// </summary>
    public string Rationale { get; set; } = string.Empty;

    /// <summary>
    /// What would make this estimate more accurate.
    /// </summary>
    public string ToImprove { get; set; } = string.Empty;
}

/// <summary>
/// A single input variable used in an assumption calculation.
/// </summary>
public class AssumptionInput
{
    /// <summary>
    /// Name of the input variable (e.g., "Estimated Users").
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// The value used (e.g., "10").
    /// </summary>
    public string Value { get; set; } = string.Empty;

    /// <summary>
    /// Where this value came from (e.g., "Derived from visual count", "User input", "Industry benchmark").
    /// </summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>
    /// Whether this is measured data or an estimate.
    /// </summary>
    public bool IsEstimated { get; set; } = true;
}






