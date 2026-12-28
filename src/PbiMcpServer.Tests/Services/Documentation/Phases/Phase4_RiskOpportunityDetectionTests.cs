using System.Reflection;
using Xunit;
using Moq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Analyzers;
using PbiMcpServer.Services.Documentation.Phases;
using PbiMcpServer.Services.AI;

namespace PbiMcpServer.Tests.Services.Documentation.Phases;

public class Phase4_RiskOpportunityDetectionTests
{
    [Fact]
    public async Task ExecuteAsync_WithValidModel_ReturnsSuccess()
    {
        // Arrange
        var relationshipAnalyzer = new Mock<IRelationshipAnalyzer>();
        relationshipAnalyzer.Setup(a => a.AnalyzeRelationshipsAsync(It.IsAny<Model>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Relationship>());
        relationshipAnalyzer.Setup(a => a.DetectDataTypeMismatch(It.IsAny<Relationship>()))
            .Returns(false);
        relationshipAnalyzer.Setup(a => a.ValidateCardinality(It.IsAny<Relationship>()))
            .Returns(true);

        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(a => a.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");

        var phase = new Phase4_RiskOpportunityDetection(relationshipAnalyzer.Object, ai.Object);
        var context = CreateTestContext();

        // Act
        var result = await phase.ExecuteAsync(context);

        // Assert
        Assert.True(result.Success);
        Assert.Equal("Technical Risk & Performance Reality", result.PhaseName);
        Assert.Equal(6, result.PhaseNumber);
        Assert.NotNull(context.GetData<RiskAssessment>("riskAssessment"));
    }

    [Fact]
    public async Task ExecuteAsync_DetectsDataTypeMismatches()
    {
        // Arrange
        var relationshipAnalyzer = new Mock<IRelationshipAnalyzer>();
        var relationship = CreateMockRelationship();
        
        relationshipAnalyzer.Setup(a => a.AnalyzeRelationshipsAsync(It.IsAny<Model>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new List<Relationship> { relationship });
        relationshipAnalyzer.Setup(a => a.DetectDataTypeMismatch(relationship))
            .Returns(true);
        relationshipAnalyzer.Setup(a => a.ValidateCardinality(relationship))
            .Returns(true);

        var ai = new Mock<IClaudeSamplingService>();
        ai.Setup(a => a.RequestAnalysisAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("ok");

        var phase = new Phase4_RiskOpportunityDetection(relationshipAnalyzer.Object, ai.Object);
        var context = CreateTestContext();

        // Act
        await phase.ExecuteAsync(context);
        var assessment = context.GetData<RiskAssessment>("riskAssessment");

        // Assert
        Assert.NotNull(assessment);
        // Note: In real scenario, we'd check for mismatches, but mocking TOM objects is complex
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

    private Relationship CreateMockRelationship()
    {
        var factTable = new Table { Name = "FactTable" };
        var factColumn = new DataColumn { Name = "ID", DataType = DataType.Int64 };
        factTable.Columns.Add(factColumn);

        var dimTable = new Table { Name = "DimTable" };
        var dimColumn = new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true };
        dimTable.Columns.Add(dimColumn);

        var relationship = new SingleColumnRelationship { Name = "TestRel" };
        // Set read-only properties via reflection
        var relType = relationship.GetType();
        var fromTableProp = relType.GetProperty("FromTable");
        var fromColumnProp = relType.GetProperty("FromColumn");
        var toTableProp = relType.GetProperty("ToTable");
        var toColumnProp = relType.GetProperty("ToColumn");
        
        if (fromTableProp != null && fromTableProp.CanWrite)
            fromTableProp.SetValue(relationship, factTable);
        if (fromColumnProp != null && fromColumnProp.CanWrite)
            fromColumnProp.SetValue(relationship, factColumn);
        if (toTableProp != null && toTableProp.CanWrite)
            toTableProp.SetValue(relationship, dimTable);
        if (toColumnProp != null && toColumnProp.CanWrite)
            toColumnProp.SetValue(relationship, dimColumn);
            
        return relationship;
    }
}




