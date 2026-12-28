using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Read.Metadata;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Read.Metadata;

public class ModelGetDescriptionsTests
{
    private readonly Mock<TomMetadataProvider> _metadataProviderMock;
    private readonly ModelGetDescriptions _capability;

    public ModelGetDescriptionsTests()
    {
        var mockConn = new Mock<TomConnectionManager>(MockBehavior.Loose);
        _metadataProviderMock = new Mock<TomMetadataProvider>(mockConn.Object, null, null);
        _capability = new ModelGetDescriptions(_metadataProviderMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.getDescriptions", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnDescriptions()
    {
        // Arrange
        var metadata = new ModelMetadata
        {
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Sales",
                    Description = "Sales table",
                    Columns = new List<ColumnMetadata>
                    {
                        new ColumnMetadata { Name = "Amount", Description = "Sales amount" }
                    },
                    Measures = new List<MeasureMetadata>
                    {
                        new MeasureMetadata { Name = "TotalSales", Description = "Total sales measure" }
                    }
                }
            }
        };
        _metadataProviderMock.Setup(m => m.GetModelMetadata(null, It.IsAny<bool>())).Returns(metadata);

        // Act
        var result = await _capability.HandleAsync(null);

        // Assert
        Assert.NotNull(result);
        var json = JsonSerializer.Serialize(result);
        using var resultDoc = JsonDocument.Parse(json);
        var root = resultDoc.RootElement;

        Assert.Equal("Sales table", root.GetProperty("tables").GetProperty("Sales").GetString());
        Assert.Equal("Sales amount", root.GetProperty("columns").GetProperty("Sales[Amount]").GetString());
        Assert.Equal("Total sales measure", root.GetProperty("measures").GetProperty("TotalSales").GetString());
    }
}















