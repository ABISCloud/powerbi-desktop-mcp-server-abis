using Xunit;
using Moq;
using Microsoft.AnalysisServices.Tabular;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Phases;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Models.BestPractices;

namespace PbiMcpServer.Tests.Services.Documentation.Phases;

public class Phase8_PowerQueryAnalysisTests
{
    [Fact(Timeout = 5000)]
    public async Task ExecuteAsync_WithValidModel_ReturnsSuccess()
    {
        // Arrange
        var logger = new Mock<ILogger<Phase8_PowerQueryAnalysis>>();
        var phase = CreatePhase(logger.Object);
        
        var model = new Model();
        model.Tables.Add(new Table { Name = "T" }); // No partitions -> NotAvailable M code but phase should succeed

        var context = new AnalysisContext
        {
            Model = model,
            Request = new AutodocRequest { ProjectName = "Test" }
        };

        // Act
        var result = await phase.ExecuteAsync(context, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal("Power Query & Usage Reality", result.PhaseName);
        Assert.Equal(5, result.PhaseNumber);

        var tables = context.GetData<List<TableMCode>>("powerQueryTables");
        Assert.NotNull(tables);
        Assert.Single(tables);
        Assert.Equal(PbiMcpServer.Models.Documentation.AnalysisAvailabilityStatus.NotAvailable, tables[0].Availability.Status);
    }

    [Fact(Timeout = 5000)]
    public async Task ExecuteAsync_WithModel_StoresPowerQueryTables()
    {
        // Arrange
        var logger = new Mock<ILogger<Phase8_PowerQueryAnalysis>>();
        var phase = CreatePhase(logger.Object);
        
        var model = new Model();
        model.Tables.Add(new Table { Name = "T" });

        var context = new AnalysisContext
        {
            Model = model,
            Request = new AutodocRequest { ProjectName = "Test" }
        };

        // Act
        var result = await phase.ExecuteAsync(context, CancellationToken.None);
        Assert.NotNull(result);
        Assert.True(result.Success, string.Join(", ", result.Errors));

        var powerQueryTables = context.GetData<List<TableMCode>>("powerQueryTables");
        Assert.NotNull(powerQueryTables);
        Assert.Single(powerQueryTables);
    }

    private static Phase8_PowerQueryAnalysis CreatePhase(ILogger<Phase8_PowerQueryAnalysis> logger)
    {
        var detector = new Mock<ITableTypeDetector>();
        detector.Setup(d => d.Detect(It.IsAny<string>(), It.IsAny<string?>()))
            .Returns(new TableTypeDetectionResult { TableType = TableType.Unknown, Reasons = new List<string>() });

        var contextAnalyzer = new Mock<IMCodeContextAnalyzer>();
        contextAnalyzer.Setup(a => a.AnalyzeAsync(It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<TableTypeDetectionResult>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<MCodeIssue>());

        return new Phase8_PowerQueryAnalysis(
            CreatePowerQuerySourceScanner(),
            detector.Object,
            contextAnalyzer.Object,
            logger);
    }

    private static PowerQuerySourceScanner CreatePowerQuerySourceScanner()
    {
        var config = new AutodocEnrichmentConfig
        {
            Version = "test",
            Features = new EnrichmentFeatures
            {
                EnableHeuristicEstimates = false,
                EnableExpensiveDataQualityChecks = false
            },
            Budgets = new EnrichmentBudgets
            {
                MaxMeasuresForDaxComplexity = 10,
                DaxComplexityOverflowPolicy = BudgetOverflowPolicy.Skip,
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
                        PatternId = "simple",
                        Regex = "^\\s*SUM\\s*\\(",
                        Weight = 1,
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
                                Regex = "Sql\\.Database\\(\\s*\\\"(?<server>[^\\\"]+)\\\"\\s*,\\s*\\\"(?<db>[^\\\"]+)\\\"",
                                TargetGroup = "server",
                                DatabaseGroup = "db",
                                AuthMethod = "Integrated/SQLAuth"
                            }
                        }
                    }
                }
            }
        };

        return new PowerQuerySourceScanner(config);
    }
}
