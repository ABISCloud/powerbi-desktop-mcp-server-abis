namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Consulting-equivalent value metrics for the documentation run.
/// </summary>
public class ConsultingValueMetrics
{
    public double ConsultingEquivalentHours { get; set; }
    public double ConservativeValue { get; set; }
    public double MarketValue { get; set; }
    public double Big4Value { get; set; }
    public double ProductCost { get; set; }
    public double ConservativeROI { get; set; }
    public double MarketROI { get; set; }
    public double Big4ROI { get; set; }
    public int TotalTokens { get; set; }
    public double PricePerToken { get; set; }
}
