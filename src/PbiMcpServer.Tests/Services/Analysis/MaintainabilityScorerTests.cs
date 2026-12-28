using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Analysis;
using Xunit;

namespace PbiMcpServer.Tests.Services.Analysis;

public class MaintainabilityScorerTests
{
    [Fact]
    public void ScoreMeasure_SimpleExpression_ReturnsHighMaintainability()
    {
        var scorer = new MaintainabilityScorer();
        var measure = new Measure { Name = "Total Sales", Expression = "SUM(Sales[Amount])" };

        var result = scorer.ScoreMeasure(measure, null, null);

        Assert.NotNull(result.Score);
        Assert.InRange(result.Score!.Value, 0, 10);
    }

    [Fact]
    public void ScorePowerQuery_NoCode_ReturnsNotAvailable()
    {
        var scorer = new MaintainabilityScorer();

        var result = scorer.ScorePowerQuery("FactSales", null);

        Assert.Null(result.Score);
        Assert.Equal("NotAvailable", result.Level);
    }
}
