using Xunit;
using Moq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Phases;
using PbiMcpServer.Services.AI;

namespace PbiMcpServer.Tests.Services.Documentation.Phases;

public class Phase3_DomainAwareAnalysisTests
{
    [Fact]
    public async Task ExecuteAsync_WithValidModel_ReturnsSuccess()
    {
        // Arrange
        var domainService = new Mock<IDomainInferenceService>();
        domainService.Setup(s => s.InferPrimaryDomain(It.IsAny<Model>()))
            .Returns("Pharmaceutical/Laboratory");
        domainService.Setup(s => s.DetectDomainPatterns(It.IsAny<List<Table>>()))
            .Returns(new List<string> { "Pattern1" });
        domainService.Setup(s => s.InferBusinessContext(It.IsAny<Model>()))
            .Returns("Test context");
        domainService.Setup(s => s.DetectDomainWithConfidence(It.IsAny<Model>(), It.IsAny<IReadOnlyList<DataSourceInfo>>(), It.IsAny<IDictionary<string, string>>()))
            .Returns(new DomainDetectionResult("pharma_qc", 0.95, new Dictionary<string, IDictionary<string, double>>(), new DomainEvidence()));

        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(s => s.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");

        var phase = new Phase3_DomainAwareAnalysis(domainService.Object, CreatePowerQuerySourceScanner(), ai.Object);
        var context = CreateTestContext();

        // Act
        var result = await phase.ExecuteAsync(context);

        // Assert
        Assert.True(result.Success, $"Phase failed with error: {string.Join(", ", result.Errors)}");
        Assert.Equal("Data Flow & Transformation Truth", result.PhaseName);
        Assert.Equal(3, result.PhaseNumber);
        Assert.Equal("Pharmaceutical/Laboratory", context.GetData<string>("primaryDomain"));
    }

    [Fact]
    public async Task ExecuteAsync_StoresDomainDataInContext()
    {
        // Arrange
        var domainService = new Mock<IDomainInferenceService>();
        domainService.Setup(s => s.InferPrimaryDomain(It.IsAny<Model>()))
            .Returns("Finance");
        domainService.Setup(s => s.DetectDomainPatterns(It.IsAny<List<Table>>()))
            .Returns(new List<string>());
        domainService.Setup(s => s.InferBusinessContext(It.IsAny<Model>()))
            .Returns("Finance context");
        domainService.Setup(s => s.DetectDomainWithConfidence(It.IsAny<Model>(), It.IsAny<IReadOnlyList<DataSourceInfo>>(), It.IsAny<IDictionary<string, string>>()))
            .Returns(new DomainDetectionResult("finance", 0.90, new Dictionary<string, IDictionary<string, double>>(), new DomainEvidence()));

        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(s => s.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");

        var phase = new Phase3_DomainAwareAnalysis(domainService.Object, CreatePowerQuerySourceScanner(), ai.Object);
        var context = CreateTestContext();

        // Act
        await phase.ExecuteAsync(context);

        // Assert
        Assert.Equal("Finance", context.GetData<string>("primaryDomain"));
        Assert.NotNull(context.GetData<List<string>>("domainPatterns"));
        Assert.NotNull(context.GetData<string>("businessContext"));
    }

    private AnalysisContext CreateTestContext()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var table = new Table { Name = "TestTable" };
        table.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(table);

        return new AnalysisContext
        {
            Model = model,
            Request = new AutodocRequest { ProjectName = "TestProject" }
        };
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




