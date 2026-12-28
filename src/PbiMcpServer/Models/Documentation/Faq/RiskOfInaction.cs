using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Faq;

public class RiskOfInaction
{
    public List<RiskHorizon> Horizons { get; set; } = new();
    public decimal TotalExpectedLoss { get; set; }
    
    /// <summary>
    /// Overall methodology explanation for the risk analysis.
    /// </summary>
    public string Methodology { get; set; } = string.Empty;
    
    /// <summary>
    /// Key assumptions that apply across all calculations.
    /// </summary>
    public List<string> KeyAssumptions { get; set; } = new();
    
    /// <summary>
    /// Disclaimer about the nature of these estimates.
    /// </summary>
    public string Disclaimer { get; set; } = string.Empty;
}

public class RiskHorizon
{
    public string Name { get; set; } = string.Empty;
    public List<RiskExposure> Risks { get; set; } = new();
    public decimal ExpectedLoss { get; set; }
}

public class RiskExposure
{
    public string Risk { get; set; } = string.Empty;
    
    /// <summary>
    /// Probability of this risk occurring (0-1).
    /// </summary>
    public decimal Likelihood { get; set; }
    
    /// <summary>
    /// Financial impact if risk occurs.
    /// </summary>
    public decimal Impact { get; set; }
    
    /// <summary>
    /// Expected loss = Likelihood × Impact.
    /// </summary>
    public decimal ExpectedLoss => Likelihood * Impact;
    
    /// <summary>
    /// Transparent trace showing how likelihood was calculated.
    /// </summary>
    public AssumptionTrace? LikelihoodTrace { get; set; }
    
    /// <summary>
    /// Transparent trace showing how impact was calculated.
    /// </summary>
    public AssumptionTrace? ImpactTrace { get; set; }
}
