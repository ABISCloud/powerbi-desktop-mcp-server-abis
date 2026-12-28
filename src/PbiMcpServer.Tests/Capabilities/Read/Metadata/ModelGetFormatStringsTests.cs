using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Read.Metadata;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Read.Metadata;

public class ModelGetFormatStringsTests
{
    private readonly Mock<TomMetadataProvider> _metadataProviderMock;
    private readonly ModelGetFormatStrings _capability;

    public ModelGetFormatStringsTests()
    {
        var mockConn = new Mock<TomConnectionManager>(MockBehavior.Loose);
        _metadataProviderMock = new Mock<TomMetadataProvider>(mockConn.Object, null, null);
        _capability = new ModelGetFormatStrings(_metadataProviderMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.getFormatStrings", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnFormatStrings()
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
                        new MeasureMetadata { Name = "TotalSales", FormatString = "$#,##0" }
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

        Assert.Equal("$#,##0", root.GetProperty("measures").GetProperty("TotalSales").GetString());
    }
}















