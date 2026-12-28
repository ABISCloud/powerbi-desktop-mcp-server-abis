using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Connection;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Connection;

public class ModelConnectTests
{
    private readonly Mock<TomConnectionManager> _connectionManagerMock;
    private readonly Mock<TomMetadataProvider> _metadataProviderMock;
    private readonly Mock<PortDiscoveryService> _portDiscoveryMock;
    private readonly ModelConnect _capability;

    public ModelConnectTests()
    {
        _connectionManagerMock = new Mock<TomConnectionManager>(MockBehavior.Loose);
        _portDiscoveryMock = new Mock<PortDiscoveryService>(null, null);
        _metadataProviderMock = new Mock<TomMetadataProvider>(_connectionManagerMock.Object, _portDiscoveryMock.Object, null);
        _capability = new ModelConnect(_connectionManagerMock.Object, _metadataProviderMock.Object, _portDiscoveryMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.connect", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_WithServerParam_ShouldConnect()
    {
        // Arrange
        using var doc = JsonDocument.Parse("{\"server\": \"localhost:12345\"}");
        _connectionManagerMock.Setup(m => m.TestConnection()).Returns(true);
        _metadataProviderMock.Setup(m => m.GetServerInfo()).Returns(new ServerInfo { Server = "localhost:12345", Databases = new List<string> { "Model" }, Connected = true });

        // Act
        var result = await _capability.HandleAsync(doc.RootElement);

        // Assert
        Assert.NotNull(result);
        var response = Assert.IsType<ConnectResponse>(result);
        Assert.True(response.Success);
        Assert.Equal("localhost:12345", response.Server);
        _connectionManagerMock.VerifySet(m => m.ConnectionString = "localhost:12345");
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_WithoutServerParam_ShouldAutoDiscover()
    {
        // Arrange
        _connectionManagerMock.Setup(m => m.ConnectionString).Returns((string?)null);
        _portDiscoveryMock.Setup(p => p.DiscoverPort()).Returns("localhost:54321");
        _connectionManagerMock.Setup(m => m.TestConnection()).Returns(true);
        _metadataProviderMock.Setup(m => m.GetServerInfo()).Returns(new ServerInfo { Server = "localhost:54321", Databases = new List<string> { "Model" }, Connected = true });

        // Act
        var result = await _capability.HandleAsync(null);

        // Assert
        Assert.NotNull(result);
        var response = Assert.IsType<ConnectResponse>(result);
        Assert.True(response.Success);
        Assert.Equal("localhost:54321", response.Server);
        _connectionManagerMock.VerifySet(m => m.ConnectionString = "localhost:54321");
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_AlreadyConnected_ShouldReturnEarly()
    {
        // Arrange
        _connectionManagerMock.Setup(m => m.ConnectionString).Returns("localhost:11111");
        _connectionManagerMock.Setup(m => m.TestConnection()).Returns(true);
        _metadataProviderMock.Setup(m => m.GetServerInfo()).Returns(new ServerInfo { Server = "localhost:11111", Databases = new List<string> { "Model" }, Connected = true });

        // Act
        var result = await _capability.HandleAsync(null);

        // Assert
        Assert.NotNull(result);
        var response = Assert.IsType<ConnectResponse>(result);
        Assert.True(response.Success);
        Assert.Equal("localhost:11111", response.Server);
        Assert.Equal("Connection already active", response.Message);
        _connectionManagerMock.VerifySet(m => m.ConnectionString = It.IsAny<string>(), Times.Never);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_DiscoveryFails_ShouldReturnFailure()
    {
        // Arrange
        _connectionManagerMock.Setup(m => m.ConnectionString).Returns((string?)null);
        _portDiscoveryMock.Setup(p => p.DiscoverPort()).Returns((string?)null);

        // Act
        var result = await _capability.HandleAsync(null);

        // Assert
        Assert.NotNull(result);
        var response = Assert.IsType<ConnectResponse>(result);
        Assert.False(response.Success);
        Assert.Contains("No Power BI Desktop instance found", response.Message);
    }
}















