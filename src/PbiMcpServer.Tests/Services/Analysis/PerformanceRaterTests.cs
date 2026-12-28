using System.Collections.Generic;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Services.Analysis;
using Xunit;

namespace PbiMcpServer.Tests.Services.Analysis;

public class PerformanceRaterTests
{
    [Fact]
    public void RateMeasure_WithIterator_PenalizesRating()
    {
        var rater = new PerformanceRater();
        var measure = new Measure
        {
            Name = "Iterating",
            Expression = "SUMX(VALUES(Date[Date]), [Sales])"
        };

        var complexity = new DaxMeasureComplexity
        {
            MeasureName = "Iterating",
            TableName = "Sales",
            Score = 12,
            Level = "High",
            PatternsDetected = new List<string>(),
            Recommendation = null
        };

        var rating = rater.RateMeasure(measure, complexity);

        Assert.NotNull(rating.Rating);
        Assert.True(rating.Rating < 8.5);
        Assert.Contains(rating.Patterns, p => p.Equals("SUMX", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RatePowerQuery_NoCode_NotAvailable()
    {
        var rater = new PerformanceRater();
        var rating = rater.RatePowerQuery("FactSales", null);

        Assert.Null(rating.Rating);
        Assert.Equal("NotAvailable", rating.Level);
    }
}
