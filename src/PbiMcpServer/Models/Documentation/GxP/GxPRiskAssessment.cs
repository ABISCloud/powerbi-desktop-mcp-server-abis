namespace PbiMcpServer.Models.Documentation.GxP;

/// <summary>
/// Basic risk assessment model for GxP documentation.
/// </summary>
public class GxPRiskAssessment
{
    public string? ImpactLevel { get; set; }
    public string? ComplexityRating { get; set; }
    public string? Summary { get; set; }
}
