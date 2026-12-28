using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Reporting;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Reporting;
using Xunit;

namespace PbiMcpServer.Tests.Services.Reporting;

public class IntermediateReportDataGathererTests
{
    private readonly Mock<TomMetadataProvider> _metadataProviderMock;
    private readonly Mock<CurrentWorkspaceService> _workspaceServiceMock;
    private readonly IntermediateReportDataGatherer _gatherer;

    public IntermediateReportDataGathererTests()
    {
        var mockConn = new Mock<PbiMcpServer.Services.Connection.TomConnectionManager>(MockBehavior.Loose);
        _metadataProviderMock = new Mock<TomMetadataProvider>(mockConn.Object, null, null);
        
        var httpClient = new System.Net.Http.HttpClient();
        var abisBridgeClient = new PbiMcpServer.Services.Documentation.AbisBridgeClient(httpClient, null, null);
        _workspaceServiceMock = new Mock<CurrentWorkspaceService>(abisBridgeClient, null);
        
        _gatherer = new IntermediateReportDataGatherer(
            _metadataProviderMock.Object,
            _workspaceServiceMock.Object);
    }

    [Fact(Timeout = 5000)]
    public async Task GatherAsync_ShouldReturnBasicReportData()
    {
        // Arrange
        var wsContext = new WorkspaceContext
        {
            WorkspaceId = "ws123",
            GraphId = "g456",
            WorkspaceName = "Test Workspace"
        };

        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Fact_Sales",
                    Description = "Sales transactions",
                    Columns = new List<ColumnMetadata>
                    {
                        new ColumnMetadata { Name = "SalesAmount", DataType = "Decimal", Description = "Amount" }
                    },
                    Measures = new List<MeasureMetadata>
                    {
                        new MeasureMetadata { Name = "Total Sales", Expression = "SUM([SalesAmount])" }
                    }
                }
            },
            Relationships = new List<RelationshipMetadata>
            {
                new RelationshipMetadata { Name = "Rel1", FromTable = "Fact_Sales", ToTable = "Dim_Date" }
            }
        };

        _workspaceServiceMock.Setup(s => s.GetRequiredCachedContext()).Returns(wsContext);
        _metadataProviderMock.Setup(m => m.GetModelMetadata(null, It.IsAny<bool>())).Returns(metadata);

        // Act
        var result = await _gatherer.GatherAsync("Test Report", "Subtitle", 3, CancellationToken.None);

        // Assert
        Assert.NotNull(result);
        Assert.Equal("Test Report", result.Title);
        Assert.Equal("Subtitle", result.Subtitle);
        Assert.Equal(3, result.WebinarNumber);
        Assert.NotNull(result.ModelSummary);
        Assert.Equal(1, result.ModelSummary.TableCount);
        Assert.Equal(1, result.ModelSummary.ColumnCount);
        Assert.Equal(1, result.ModelSummary.MeasureCount);
        Assert.Equal(1, result.ModelSummary.RelationshipCount);
        Assert.NotNull(result.DescriptionCoverage);
        Assert.NotNull(result.Effort);
        Assert.NotNull(result.Timeline);
    }

    [Fact(Timeout = 5000)]
    public async Task GatherAsync_WithoutDescriptionCoverage_ShouldCalculateFromModel()
    {
        // Arrange
        var wsContext = new WorkspaceContext
        {
            WorkspaceId = "ws123",
            GraphId = "g456",
            WorkspaceName = "Test Workspace"
        };

        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Table1",
                    Description = "Has description",
                    Columns = new List<ColumnMetadata>
                    {
                        new ColumnMetadata { Name = "Col1", DataType = "String", Description = "Described" },
                        new ColumnMetadata { Name = "Col2", DataType = "Int", Description = null }
                    },
                    Measures = new List<MeasureMetadata>()
                }
            },
            Relationships = new List<RelationshipMetadata>()
        };

        _workspaceServiceMock.Setup(s => s.GetRequiredCachedContext()).Returns(wsContext);
        _metadataProviderMock.Setup(m => m.GetModelMetadata(null, It.IsAny<bool>())).Returns(metadata);

        // Act
        var result = await _gatherer.GatherAsync("Test", null, null, CancellationToken.None);

        // Assert
        Assert.NotNull(result.DescriptionCoverage);
        Assert.Equal(1, result.DescriptionCoverage.TablesDocumented);
        Assert.Equal(1, result.DescriptionCoverage.ColumnsDocumented);
        Assert.Equal(3, result.DescriptionCoverage.TotalObjects); // 1 table + 2 columns + 0 measures
    }

    [Fact(Timeout = 5000)]
    public async Task GatherAsync_ShouldCalculateEffortMetrics()
    {
        // Arrange
        var wsContext = new WorkspaceContext
        {
            WorkspaceId = "ws123",
            GraphId = "g456",
            WorkspaceName = "Test Workspace"
        };

        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Table1",
                    Columns = new List<ColumnMetadata>
                    {
                        new ColumnMetadata { Name = "Col1", DataType = "String" },
                        new ColumnMetadata { Name = "Col2", DataType = "Int" }
                    },
                    Measures = new List<MeasureMetadata>
                    {
                        new MeasureMetadata { Name = "Measure1", Expression = "SUM(Col1)" }
                    }
                }
            },
            Relationships = new List<RelationshipMetadata>()
        };

        _workspaceServiceMock.Setup(s => s.GetRequiredCachedContext()).Returns(wsContext);
        _metadataProviderMock.Setup(m => m.GetModelMetadata(null, It.IsAny<bool>())).Returns(metadata);

        // Act
        var result = await _gatherer.GatherAsync("Test", null, null, CancellationToken.None);

        // Assert
        Assert.NotNull(result.Effort);
        Assert.NotNull(result.Effort.CurrentWebinar);
        // (1 table + 2 columns + 1 measure) * 0.15 = 0.60 hours manual
        Assert.Equal(0.60, result.Effort.CurrentWebinar.ManualEquivalentHours);
        // hoursSaved = 0.60 - (0.60 * 0.2) = 0.48 hours
        // costSaved = 0.48 * 125 = 60.00 EUR
        Assert.Equal(60.00, result.Effort.CurrentWebinar.CostSaved);
    }

    [Fact(Timeout = 5000)]
    public async Task GatherAsync_ShouldGenerateTimelineEvents()
    {
        // Arrange
        var wsContext = new WorkspaceContext
        {
            WorkspaceId = "ws123",
            GraphId = "g456",
            WorkspaceName = "Test Workspace"
        };

        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>(),
            Relationships = new List<RelationshipMetadata>()
        };

        _workspaceServiceMock.Setup(s => s.GetRequiredCachedContext()).Returns(wsContext);
        _metadataProviderMock.Setup(m => m.GetModelMetadata(null, It.IsAny<bool>())).Returns(metadata);

        // Act
        var result = await _gatherer.GatherAsync("Test", null, 3, CancellationToken.None);

        // Assert
        Assert.NotNull(result.Timeline);
        Assert.NotEmpty(result.Timeline);
        // Should have events for WEBINAR 0, 1, 2, 3 (current)
        var currentEvent = result.Timeline.Find(e => e.Tag == "WEBINAR#003");
        Assert.NotNull(currentEvent);
        Assert.True(currentEvent.Completed);
    }

    [Fact(Timeout = 5000)]
    public async Task GatherAsync_WithoutWorkspaceContext_ShouldThrow()
    {
        // Arrange
        _workspaceServiceMock.Setup(s => s.GetRequiredCachedContext())
            .Throws(new InvalidOperationException("Workspace context not initialized"));

        // Act & Assert
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await _gatherer.GatherAsync("Test", null, null, CancellationToken.None));
    }
}
