using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Connection;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Connection;

public class ModelListPortsTests
{
    private readonly Mock<PortDiscoveryService> _portDiscoveryMock;
    private readonly ModelListPorts _capability;

    public ModelListPortsTests()
    {
        _portDiscoveryMock = new Mock<PortDiscoveryService>(null, null);
        _capability = new ModelListPorts(_portDiscoveryMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.listPorts", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnPorts()
    {
        // Arrange
        var ports = new List<PortInfo>
        {
            new PortInfo { Server = "localhost:12345", Port = 12345, Databases = new List<string> { "Model" } },
            new PortInfo { Server = "localhost:54321", Port = 54321, Databases = new List<string> { "Other" } }
        };
        _portDiscoveryMock.Setup(p => p.GetAllPortInfo()).Returns(ports);

        // Act
        var result = await _capability.HandleAsync(null);

        // Assert
        Assert.NotNull(result);
        var json = JsonSerializer.Serialize(result);
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        Assert.True(root.TryGetProperty("ports", out var portsProp));
        Assert.Equal(2, portsProp.GetArrayLength());
        Assert.Equal(2, root.GetProperty("count").GetInt32());
        Assert.Equal("localhost:12345", portsProp[0].GetProperty("Server").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldThrowInvalidOperationException_WhenServiceFails()
    {
        // Arrange
        _portDiscoveryMock.Setup(p => p.GetAllPortInfo()).Throws(new Exception("discovery failed"));

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _capability.HandleAsync(null));
        Assert.Contains("Failed to list ports", ex.Message);
        Assert.Contains("discovery failed", ex.Message);
    }
}












