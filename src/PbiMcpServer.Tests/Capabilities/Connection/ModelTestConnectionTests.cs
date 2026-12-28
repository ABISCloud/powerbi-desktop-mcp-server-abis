using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Connection;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Connection;

public class ModelTestConnectionTests
{
    private readonly Mock<TomConnectionManager> _connectionManagerMock;
    private readonly ModelTestConnection _capability;

    public ModelTestConnectionTests()
    {
        _connectionManagerMock = new Mock<TomConnectionManager>(MockBehavior.Loose);
        _capability = new ModelTestConnection(_connectionManagerMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.testConnection", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_WhenNotConnected_ShouldReturnFailure()
    {
        // Arrange
        _connectionManagerMock.Setup(m => m.TestConnection()).Returns(false);

        // Act
        var result = await _capability.HandleAsync(null);

        // Assert
        Assert.NotNull(result);
        var response = Assert.IsType<TestConnectionResponse>(result);
        Assert.False(response.Connected);
        Assert.Contains("Connection is not active", response.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_WhenExceptionOccurs_ShouldReturnFailureResponse()
    {
        // Arrange
        _connectionManagerMock.Setup(m => m.TestConnection()).Throws(new Exception("fatal error"));

        // Act
        var result = await _capability.HandleAsync(null);

        // Assert
        Assert.NotNull(result);
        var response = Assert.IsType<TestConnectionResponse>(result);
        Assert.False(response.Connected);
        Assert.Contains("fatal error", response.Message);
    }
}












