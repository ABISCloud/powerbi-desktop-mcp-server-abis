using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Analysis;

public class RunDmvTests
{
    private readonly Mock<DmvQueryService> _dmvServiceMock;
    private readonly RunDmv _capability;

    public RunDmvTests()
    {
        _dmvServiceMock = new Mock<DmvQueryService>(new TomConnectionManager(), null);
        _capability = new RunDmv(_dmvServiceMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.runDmv", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnError_WhenNoParams()
    {
        // Arrange
        using var doc = JsonDocument.Parse("{}");
        var parameters = doc.RootElement;

        // Act
        var result = await _capability.HandleAsync(parameters);

        // Assert
        Assert.NotNull(result);
        var json = JsonSerializer.Serialize(result);
        using var resultDoc = JsonDocument.Parse(json);
        var root = resultDoc.RootElement;

        Assert.False(root.GetProperty("success").GetBoolean());
        Assert.Contains("Either 'query' or 'preset' parameter is required", root.GetProperty("error").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldExecuteQuery()
    {
        // Arrange
        using var doc = JsonDocument.Parse("{\"query\":\"SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES\"}");
        var parameters = doc.RootElement;

        var dmvResult = new List<Dictionary<string, object?>>
        {
            new() { ["TableID"] = "1" }
        };

        _dmvServiceMock
            .Setup(s => s.ExecuteQueryAsDictionaryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dmvResult);

        // Act
        var result = await _capability.HandleAsync(parameters);

        // Assert
        Assert.NotNull(result);
        var json = JsonSerializer.Serialize(result);
        using var resultDoc = JsonDocument.Parse(json);
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(1, root.GetProperty("row_count").GetInt32());
    }
}

