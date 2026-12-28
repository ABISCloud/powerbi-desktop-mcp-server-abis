using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Read.Metadata;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Read.Metadata;

public class ModelGetDisplayFoldersTests
{
    private readonly Mock<TomMetadataProvider> _metadataProviderMock;
    private readonly ModelGetDisplayFolders _capability;

    public ModelGetDisplayFoldersTests()
    {
        var mockConn = new Mock<TomConnectionManager>(MockBehavior.Loose);
        _metadataProviderMock = new Mock<TomMetadataProvider>(mockConn.Object, null, null);
        _capability = new ModelGetDisplayFolders(_metadataProviderMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.getDisplayFolders", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnDisplayFolders()
    {
        // Arrange
        var metadata = new ModelMetadata
        {
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Sales",
                    Measures = new List<MeasureMetadata>
                    {
                        new MeasureMetadata { Name = "TotalSales", DisplayFolder = "KPIs" },
                        new MeasureMetadata { Name = "SalesCount", DisplayFolder = "KPIs" },
                        new MeasureMetadata { Name = "Other", DisplayFolder = null }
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

        var folders = root.GetProperty("folders");
        Assert.Equal(2, folders.EnumerateObject().Count()); // KPIs and Root
        Assert.Equal(2, folders.GetProperty("KPIs").GetArrayLength());
        Assert.Equal(1, folders.GetProperty("Root").GetArrayLength());
    }
}















