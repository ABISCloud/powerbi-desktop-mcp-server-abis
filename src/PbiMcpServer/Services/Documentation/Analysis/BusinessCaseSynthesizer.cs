using System;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Faq;
using BusinessCaseModel = PbiMcpServer.Models.Documentation.Faq.BusinessCase;

namespace PbiMcpServer.Services.Documentation.Analysis;

/// <summary>
/// Builds investment, savings, and ROI outputs for the business case section.
/// </summary>
public class BusinessCaseSynthesizer
{
    private readonly RoiCalculator _roiCalculator;

    public BusinessCaseSynthesizer(RoiCalculator roiCalculator)
    {
        _roiCalculator = roiCalculator ?? throw new ArgumentNullException(nameof(roiCalculator));
    }

    public BusinessCaseModel Build(AnalysisContext context, CostConfiguration costConfig)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (costConfig == null) throw new ArgumentNullException(nameof(costConfig));

        var investment = _roiCalculator.EstimateInvestments(context, costConfig);
        var savings = _roiCalculator.EstimateAnnualSavings(context, costConfig);
        var roi = _roiCalculator.CalculateRoi(investment, savings, costConfig);

        return new BusinessCaseModel
        {
            Investment = investment,
            Savings = savings,
            Roi = roi
        };
    }
}

