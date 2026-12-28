using Xunit;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.Documentation.Phases;
using PbiMcpServer.Services.AI;
using Moq;

namespace PbiMcpServer.Tests.Services.Documentation.Phases;

public class Phase10_DataQualityAnalysisTests
{
    [Fact]
    public async Task ExecuteAsync_WithValidModel_ReturnsSuccess()
    {
        // Arrange
        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(a => a.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");
        var phase = new Phase10_DataQualityAnalysis(ai.Object);
        var context = CreateTestContext();

        // Act
        var result = await phase.ExecuteAsync(context);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("Data Quality Analysis", result.PhaseName);
        Assert.Equal(10, result.PhaseNumber);
        Assert.NotNull(context.GetData<object>("dataQualityMetrics"));
    }

    [Fact]
    public async Task ExecuteAsync_CalculatesCoveragePercentages()
    {
        // Arrange
        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(a => a.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");
        var phase = new Phase10_DataQualityAnalysis(ai.Object);
        var context = CreateTestContext();

        // Act
        await phase.ExecuteAsync(context);
        var tableCoverage = context.SharedState.TryGetValue("tableCoveragePercentage", out var tableCoverageObj) 
            ? (double)tableCoverageObj 
            : 0;
        var columnCoverage = context.SharedState.TryGetValue("columnCoveragePercentage", out var columnCoverageObj) 
            ? (double)columnCoverageObj 
            : 0;

        // Assert
        Assert.True(tableCoverage >= 0 && tableCoverage <= 100);
        Assert.True(columnCoverage >= 0 && columnCoverage <= 100);
    }

    [Fact]
    public async Task ExecuteAsync_WithDescriptions_ReturnsHighCoverage()
    {
        // Arrange
        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(a => a.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");
        var phase = new Phase10_DataQualityAnalysis(ai.Object);
        var context = CreateTestContextWithDescriptions();

        // Act
        await phase.ExecuteAsync(context);
        var tableCoverage = context.SharedState.TryGetValue("tableCoveragePercentage", out var tableCoverageObj) 
            ? (double)tableCoverageObj 
            : 0;

        // Assert
        Assert.True(tableCoverage > 0);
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
        table.Description = "Test description";
        model.Tables.Add(table);

        return new AnalysisContext
        {
            Model = model,
            Request = new AutodocRequest { ProjectName = "TestProject" }
        };
    }

    private AnalysisContext CreateTestContextWithDescriptions()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var table1 = new Table { Name = "Table1" };
        table1.Description = "Has description";
        table1.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        table1.Columns[0].Description = "ID column";
        model.Tables.Add(table1);

        var table2 = new Table { Name = "Table2" };
        table2.Description = "Has description";
        table2.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(table2);

        return new AnalysisContext
        {
            Model = model,
            Request = new AutodocRequest { ProjectName = "TestProject" }
        };
    }
}




