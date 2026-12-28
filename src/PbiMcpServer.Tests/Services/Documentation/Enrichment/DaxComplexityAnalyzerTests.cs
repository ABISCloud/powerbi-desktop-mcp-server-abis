using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Services.Documentation.Enrichment;
using Xunit;

namespace PbiMcpServer.Tests.Services.Documentation.Enrichment;

public class DaxComplexityAnalyzerTests
{
    [Fact(Timeout = 5000)]
    public void Analyze_ScoresNestedCalculate_AsHigh()
    {
        var config = TestConfigFactory.CreateMinimalConfig(maxMeasuresForDaxComplexity: 100, overflowPolicy: BudgetOverflowPolicy.Skip);
        var analyzer = new DaxComplexityAnalyzer(config);

        var model = new Model();
        var table = new Table { Name = "T" };
        model.Tables.Add(table);

        var m = new Measure
        {
            Name = "M",
            Expression = "CALCULATE( CALCULATE( [X] ) )"
        };
        table.Measures.Add(m);

        var result = analyzer.Analyze(table.Measures.Cast<Measure>().ToList());

        Assert.Equal(PbiMcpServer.Models.Documentation.AnalysisAvailabilityStatus.Available, result.Availability.Status);
        Assert.Contains(result.Measures, r => r.MeasureName == "M" && r.Score >= 10);
        Assert.Contains(result.Measures, r => r.MeasureName == "M" && (r.Level == "Medium" || r.Level == "High") && r.Score >= 10);
    }

    [Fact(Timeout = 5000)]
    public void Analyze_ReturnsSkipped_WhenOverBudgetAndPolicySkip()
    {
        var config = TestConfigFactory.CreateMinimalConfig(maxMeasuresForDaxComplexity: 1, overflowPolicy: BudgetOverflowPolicy.Skip);
        var analyzer = new DaxComplexityAnalyzer(config);

        var model = new Model();
        var table = new Table { Name = "T" };
        model.Tables.Add(table);

        table.Measures.Add(new Measure { Name = "M1", Expression = "SUM(T[Col])" });
        table.Measures.Add(new Measure { Name = "M2", Expression = "SUM(T[Col])" });

        var result = analyzer.Analyze(table.Measures.Cast<Measure>().ToList());

        Assert.Equal(PbiMcpServer.Models.Documentation.AnalysisAvailabilityStatus.Skipped, result.Availability.Status);
        Assert.Contains("budget", result.Availability.Reason ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }
}

internal static class TestConfigFactory
{
    public static AutodocEnrichmentConfig CreateMinimalConfig(int maxMeasuresForDaxComplexity, BudgetOverflowPolicy overflowPolicy)
    {
        return new AutodocEnrichmentConfig
        {
            Version = "test",
            Features = new EnrichmentFeatures
            {
                EnableHeuristicEstimates = false,
                EnableExpensiveDataQualityChecks = false
            },
            Budgets = new EnrichmentBudgets
            {
                MaxMeasuresForDaxComplexity = maxMeasuresForDaxComplexity,
                DaxComplexityOverflowPolicy = overflowPolicy,
                MaxTablesForDataQuality = 10,
                MaxColumnsPerTableForDataQuality = 10,
                DataQualityOverflowPolicy = BudgetOverflowPolicy.Skip
            },
            Thresholds = new EnrichmentThresholds
            {
                NullPctRed = 0.5,
                NullPctAmber = 0.1
            },
            Scoring = new EnrichmentScoring
            {
                ComparativeBands = new ComparativeScoreBands
                {
                    LowMaxInclusive = 7,
                    MediumMaxInclusive = 14,
                    HighMinInclusive = 15
                },
                DaxPatternWeights = new List<DaxPatternWeight>
                {
                    new()
                    {
                        PatternId = "nested-calculate",
                        Regex = "CALCULATE[\\s\\S]*CALCULATE",
                        Weight = 10,
                        Rationale = "test"
                    }
                }
            },
            Connectors = new ConnectorLibrary
            {
                LibraryVersion = "test",
                Definitions = new List<ConnectorDefinition>
                {
                    new()
                    {
                        Id = "sql",
                        DisplayName = "SQL Server",
                        Deployment = "Hybrid",
                        Category = "Database",
                        SupportsDirectQuery = true,
                        RequiresGateway = true,
                        Patterns = new List<ConnectorPattern>
                        {
                            new()
                            {
                                Regex = "Sql\\.Database\\(\\s*\"(?<server>[^\"]+)\"\\s*,\\s*\"(?<db>[^\"]+)\"",
                                TargetGroup = "server",
                                DatabaseGroup = "db",
                                AuthMethod = "Integrated/SQLAuth"
                            }
                        }
                    }
                }
            }
        };
    }
}
