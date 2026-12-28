using PbiMcpServer.Services.Reporting;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

/// <summary>
/// Regression baseline over the EXISTING ReportJsonAnalyzer, run against the synthetic
/// master_reference_report.json fixture (see Fixtures/README.md -- not Desktop-verified,
/// used only to catch accidental behavior drift as this feature's code touches nearby areas).
/// </summary>
public class ReportJsonAnalyzerRegressionTests
{
    [Fact]
    public void MasterReference_PageCountAndNames_AreStable()
    {
        var analysis = new ReportJsonAnalyzer().Analyze(Fixtures.Read(Fixtures.MasterReference), "summary");

        Assert.Equal(2, analysis.PageCount);
        Assert.Equal("Sales Overview", analysis.Pages[0].DisplayName);
        Assert.Equal("Regional Breakdown", analysis.Pages[1].DisplayName);
    }

    [Fact]
    public void MasterReference_VisualTypeCounts_AreStable()
    {
        var analysis = new ReportJsonAnalyzer().Analyze(Fixtures.Read(Fixtures.MasterReference), "summary");

        Assert.Equal(2, analysis.Pages[0].VisualCount);
        Assert.True(analysis.Pages[0].VisualTypes.ContainsKey("tableEx"));
        Assert.True(analysis.Pages[0].VisualTypes.ContainsKey("lineChart"));

        Assert.Equal(2, analysis.Pages[1].VisualCount);
        Assert.True(analysis.Pages[1].VisualTypes.ContainsKey("pieChart"));
        Assert.True(analysis.Pages[1].VisualTypes.ContainsKey("slicer"));
    }

    [Fact]
    public void MasterReference_EntityUsage_IncludesExpectedFields()
    {
        var analysis = new ReportJsonAnalyzer().Analyze(Fixtures.Read(Fixtures.MasterReference), "summary");

        var entities = analysis.EntityUsage.Select(e => e.Entity).ToList();
        Assert.Contains("Sales.TotalSalesAmount", entities);
        Assert.Contains("Customer.Country", entities);
        Assert.Contains("Product.Category", entities);
        Assert.Contains("Date.Month", entities);
    }
}
