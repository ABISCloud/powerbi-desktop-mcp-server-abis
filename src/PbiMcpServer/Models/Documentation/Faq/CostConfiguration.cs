namespace PbiMcpServer.Models.Documentation.Faq;

/// <summary>
/// Configurable cost parameters used for ROI and business case calculations.
/// </summary>
public class CostConfiguration
{
    public decimal HourlyRate { get; set; } = 150m;
    public decimal StorageCostPerGbMonth { get; set; } = 10m;
    public decimal RefreshCostPerMinute { get; set; } = 2m;
    public decimal SupportTicketCost { get; set; } = 75m;
    public decimal DiscountRate { get; set; } = 0.08m;
    public int ProjectionYears { get; set; } = 3;
}

