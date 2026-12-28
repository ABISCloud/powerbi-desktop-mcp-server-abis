using Xunit;
using Moq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Analyzers;
using PbiMcpServer.Services.Documentation.Phases;
using PbiMcpServer.Services.AI;

namespace PbiMcpServer.Tests.Services.Documentation.Phases;

public class Phase5_MeasureGenerationTests
{
    [Fact]
    public async Task ExecuteAsync_WithValidTables_ReturnsSuccess()
    {
        // Arrange
        var measureAnalyzer = new Mock<IMeasureAnalyzer>();
        var candidates = new List<MeasureCandidate>
        {
            new MeasureCandidate { Name = "TotalRecords", Phase = 1, Priority = "Essential" }
        };
        measureAnalyzer.Setup(a => a.GenerateMeasureCandidatesAsync(
            It.IsAny<Model>(),
            It.IsAny<List<TableAnalysis>>(),
            It.IsAny<CancellationToken>()))
            .ReturnsAsync(candidates);

        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(a => a.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");

        var phase = new Phase5_MeasureGeneration(measureAnalyzer.Object, ai.Object);
        var context = CreateTestContext();

        // Act
        var result = await phase.ExecuteAsync(context);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("Semantic & Analytical Expansion", result.PhaseName);
        Assert.Equal(7, result.PhaseNumber);
        Assert.NotNull(context.GetData<List<MeasureCandidate>>("measureCandidates"));
    }

    [Fact]
    public async Task ExecuteAsync_WithoutTables_ReturnsFailedResult()
    {
        // Arrange
        var measureAnalyzer = new Mock<IMeasureAnalyzer>();
        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(a => a.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");

        var phase = new Phase5_MeasureGeneration(measureAnalyzer.Object, ai.Object);
        var context = CreateTestContextWithoutTables();

        // Act
        var result = await phase.ExecuteAsync(context);

        // Assert
        Assert.False(result.Success);
        Assert.Equal("Semantic & Analytical Expansion", result.PhaseName);
        Assert.Equal(7, result.PhaseNumber);
        Assert.Contains("Tables not found in context", result.Errors.FirstOrDefault() ?? "");
    }
    
    private AnalysisContext CreateTestContextWithoutTables()
    {
        var server = new Server();
        var database = new Database("TestDB");
        var model = new Model();
        database.Model = model; // Assign model BEFORE adding to server
        server.Databases.Add(database);

        var table = new Table { Name = "TestTable" };
        table.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(table);

        var context = new AnalysisContext
        {
            Model = model,
            Request = new AutodocRequest { ProjectName = "TestProject" }
        };
        // Intentionally don't set tables in context

        return context;
    }

    private AnalysisContext CreateTestContext()
    {
        var server = new Server();
        var database = new Database("TestDB");
        var model = new Model();
        database.Model = model; // Assign model BEFORE adding to server
        server.Databases.Add(database);

        var table = new Table { Name = "TestTable" };
        table.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(table);

        var context = new AnalysisContext
        {
            Model = model,
            Request = new AutodocRequest { ProjectName = "TestProject" }
        };

        // Set tables in context (required for Phase 4)
        context.SetData("tables", new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "TestTable", Type = "Fact" }
        });

        return context;
    }
}




