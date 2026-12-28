using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation.Faq;

public class BusinessCase
{
    public InvestmentSummary Investment { get; set; } = new();
    public AnnualSavings Savings { get; set; } = new();
    public RoiAnalysis Roi { get; set; } = new();
}

public class InvestmentSummary
{
    public List<InvestmentLineItem> LineItems { get; set; } = new();
    public decimal TotalLaborHours { get; set; }
    public decimal TotalCost { get; set; }
}

public class InvestmentLineItem
{
    public string Recommendation { get; set; } = string.Empty;
    public decimal LaborHours { get; set; }
    public decimal HourlyRate { get; set; }
    public decimal ToolCost { get; set; }
    public decimal Total => (LaborHours * HourlyRate) + ToolCost;
}

public class AnnualSavings
{
    public decimal RefreshTimeSavings { get; set; }
    public decimal DeveloperProductivity { get; set; }
    public decimal StorageOptimization { get; set; }
    public decimal ReducedSupportCost { get; set; }
    public decimal TotalAnnualSavings =>
        RefreshTimeSavings + DeveloperProductivity + StorageOptimization + ReducedSupportCost;
}

public class RoiAnalysis
{
    public decimal PaybackPeriodMonths { get; set; }
    public decimal Year1RoiPercent { get; set; }
    public decimal ThreeYearNpv { get; set; }
}

