using PbiMcpServer.Models.Documentation;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Calculates consulting-equivalent value and ROI for document generation.
/// </summary>
public class ConsultingValueCalculator
{
    private const double CONSULTING_RATE_CONSERVATIVE = 180.0; // EUR per hour
    private const double CONSULTING_RATE_MARKET = 220.0;       // EUR per hour
    private const double CONSULTING_RATE_BIG4 = 280.0;         // EUR per hour
    private const double DEFAULT_PRODUCT_COST = 5000.0;        // EUR (configurable)
    
    private readonly ILogger<ConsultingValueCalculator>? _logger;

    public ConsultingValueCalculator(ILogger<ConsultingValueCalculator>? logger = null)
    {
        _logger = logger;
    }
    
    public ConsultingValueMetrics Calculate(
        double consultingHours,
        int totalTokens,
        double? productCostOverride = null)
    {
        var productCost = productCostOverride ?? DEFAULT_PRODUCT_COST;

        var conservativeValue = consultingHours * CONSULTING_RATE_CONSERVATIVE;
        var marketValue = consultingHours * CONSULTING_RATE_MARKET;
        var big4Value = consultingHours * CONSULTING_RATE_BIG4;

        var conservativeRoi = CalculateRoi(conservativeValue, productCost);
        var marketRoi = CalculateRoi(marketValue, productCost);
        var big4Roi = CalculateRoi(big4Value, productCost);

        var pricePerToken = totalTokens > 0 ? marketValue / totalTokens : 0.0;

        var metrics = new ConsultingValueMetrics
        {
            ConsultingEquivalentHours = consultingHours,
            ConservativeValue = conservativeValue,
            MarketValue = marketValue,
            Big4Value = big4Value,
            ProductCost = productCost,
            ConservativeROI = conservativeRoi,
            MarketROI = marketRoi,
            Big4ROI = big4Roi,
            TotalTokens = totalTokens,
            PricePerToken = pricePerToken
        };

        _logger?.LogInformation("Consulting value calculation complete: Hours={Hours:F1}, MarketValue={Market:F0} EUR, ROI={ROI:F0}%, PricePerToken={Price:F4} EUR",
            metrics.ConsultingEquivalentHours, metrics.MarketValue, metrics.MarketROI, metrics.PricePerToken);

        return metrics;
    }

    private static double CalculateRoi(double replacedValue, double productCost)
    {
        if (productCost <= 0) return 0;
        return ((replacedValue - productCost) / productCost) * 100.0;
    }
}
