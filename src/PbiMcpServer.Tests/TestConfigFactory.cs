using System.Collections.Generic;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Tests;

public static class TestConfigFactory
{
    public static AutodocEnrichmentConfig CreateMinimalConfig()
    {
        return new AutodocEnrichmentConfig
        {
            Version = "test",
            Features = new EnrichmentFeatures { EnableHeuristicEstimates = false, EnableExpensiveDataQualityChecks = false },
            Connectors = new ConnectorLibrary
            {
                LibraryVersion = "test",
                Definitions = new List<ConnectorDefinition>
                {
                    new ConnectorDefinition
                    {
                        Id = "stub",
                        DisplayName = "Stub",
                        Deployment = "cloud",
                        Category = "db",
                        SupportsDirectQuery = false,
                        RequiresGateway = false,
                        Patterns = new List<ConnectorPattern>
                        {
                            new ConnectorPattern { Regex = ".*", TargetGroup = "source" }
                        }
                    }
                }
            },
            Budgets = new EnrichmentBudgets
            {
                MaxMeasuresForDaxComplexity = 10,
                DaxComplexityOverflowPolicy = BudgetOverflowPolicy.Skip,
                MaxTablesForDataQuality = 10,
                MaxColumnsPerTableForDataQuality = 10,
                DataQualityOverflowPolicy = BudgetOverflowPolicy.Skip
            },
            Thresholds = new EnrichmentThresholds { NullPctRed = 0.5, NullPctAmber = 0.1 },
            Scoring = new EnrichmentScoring
            {
                ComparativeBands = new ComparativeScoreBands { HighMinInclusive = 12, MediumMaxInclusive = 8, LowMaxInclusive = 4 },
                DaxPatternWeights = new[] { new DaxPatternWeight { PatternId = "simple", Regex = "SUM", Weight = 1, Rationale = "simple" } }
            }
        };
    }
}

