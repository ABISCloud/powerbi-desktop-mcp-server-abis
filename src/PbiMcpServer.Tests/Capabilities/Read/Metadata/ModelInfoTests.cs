using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Read.Metadata;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Read.Metadata;

public class ModelInfoTests
{
    private readonly Mock<TomMetadataProvider> _metadataProviderMock;
    private readonly ModelInfo _capability;

    public ModelInfoTests()
    {
        var mockConn = new Mock<TomConnectionManager>(MockBehavior.Loose);
        _metadataProviderMock = new Mock<TomMetadataProvider>(mockConn.Object, null, null);
        _capability = new ModelInfo(_metadataProviderMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.info", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnServerInfo()
    {
        // Arrange
        var info = new ServerInfo
        {
            Server = "localhost:12345",
            Databases = new List<string> { "Model" },
            Connected = true
        };
        _metadataProviderMock.Setup(m => m.GetServerInfo()).Returns(info);

        // Act
        var result = await _capability.HandleAsync(null);

        // Assert
        Assert.NotNull(result);
        var response = Assert.IsType<ServerInfo>(result);
        Assert.Equal("localhost:12345", response.Server);
        Assert.True(response.Connected);
        Assert.Single(response.Databases);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldThrowInvalidOperationException_WhenProviderFails()
    {
        // Arrange
        _metadataProviderMock.Setup(m => m.GetServerInfo()).Throws(new Exception("provider error"));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _capability.HandleAsync(null));
        Assert.Contains("Failed to get server info", ex.Message);
    }
}















