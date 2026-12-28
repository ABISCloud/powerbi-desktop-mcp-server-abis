using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.V2;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Connection;

/// <summary>
/// The connection target can come from an LLM tool argument, so it must never leave this machine.
/// Regression: pbi_connect passed any value containing ':' straight to TOM, so an agent could be
/// pointed at a remote Analysis Services or XMLA endpoint under the user's Windows identity.
/// </summary>
public class LocalEndpointTests
{
    [Theory]
    [InlineData("51234", "localhost:51234")]
    [InlineData(" 51234 ", "localhost:51234")]
    [InlineData("localhost:51234", "localhost:51234")]
    [InlineData("LOCALHOST:51234", "localhost:51234")]
    [InlineData("127.0.0.1:51234", "127.0.0.1:51234")]
    [InlineData("[::1]:51234", "[::1]:51234")]
    [InlineData("1", "localhost:1")]
    [InlineData("65535", "localhost:65535")]
    public void TryNormalize_AcceptsLoopbackEndpoints(string input, string expected)
    {
        Assert.True(LocalEndpoint.TryNormalize(input, out var server));
        Assert.Equal(expected, server);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("0")]
    [InlineData("65536")]
    [InlineData("-1")]
    [InlineData("localhost")]
    [InlineData("localhost:")]
    [InlineData("localhost:0")]
    [InlineData("localhost:99999")]
    [InlineData("ssas.corp.example:2383")]
    [InlineData("10.0.0.5:2383")]
    [InlineData("127.0.0.2:51234")]
    [InlineData("localhost.evil.example:51234")]
    [InlineData("evil.example\\localhost:51234")]
    [InlineData("localhost:51234;Initial Catalog=x")]
    [InlineData("Data Source=localhost:51234")]
    [InlineData("Data Source=evil.example;Password=x")]
    [InlineData("powerbi://api.powerbi.com/v1.0/myorg/Workspace")]
    [InlineData("asazure://westeurope.asazure.windows.net/server")]
    [InlineData("http://localhost:51234")]
    [InlineData("\\\\fileserver\\share")]
    [InlineData("localhost:51234\nevil.example:2383")]
    public void TryNormalize_RefusesEverythingElse(string? input)
    {
        Assert.False(LocalEndpoint.TryNormalize(input, out var server));
        Assert.Equal(string.Empty, server);
    }

    // ── TomConnectionManager: the single place every connect path goes through ──

    [Theory]
    [InlineData("ssas.corp.example:2383")]
    [InlineData("Data Source=evil.example")]
    [InlineData("powerbi://api.powerbi.com/v1.0/myorg/Workspace")]
    public void ConnectionManager_RefusesRemoteTargets(string target)
    {
        using var connectionManager = new TomConnectionManager();

        var ex = Assert.Throws<ArgumentException>(() => connectionManager.ConnectionString = target);

        Assert.Contains("on this machine", ex.Message);
        Assert.Null(connectionManager.ConnectionString);
    }

    [Fact]
    public void ConnectionManager_AcceptsAndNormalizesLocalTargets()
    {
        using var connectionManager = new TomConnectionManager();

        connectionManager.ConnectionString = "51234";
        Assert.Equal("localhost:51234", connectionManager.ConnectionString);

        connectionManager.ConnectionString = "localhost:60001";
        Assert.Equal("localhost:60001", connectionManager.ConnectionString);

        connectionManager.ConnectionString = null;
        Assert.Null(connectionManager.ConnectionString);
    }

    // ── pbi_connect ───────────────────────────────────────────────────────────

    private static (PbiConnect Capability, Mock<TomConnectionManager> Connection) CreatePbiConnect()
    {
        var model = new Model { Culture = "en-US" };
        var database = new Database { Name = "Model", CompatibilityLevel = 1601 };
        database.Model = model;

        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.GetModel()).Returns(model);

        var connection = new Mock<TomConnectionManager>();
        connection.SetupProperty(c => c.ConnectionString);
        connection.Setup(c => c.TestConnection()).Returns(true);

        var discovery = new Mock<PortDiscoveryService>(null, "C:\\does-not-exist");
        discovery.Setup(d => d.GetAllPortInfo()).Returns(new List<PortInfo>());

        return (new PbiConnect(connection.Object, discovery.Object, modelOps.Object), connection);
    }

    private static async Task<JsonElement> Call(PbiConnect capability, string argumentsJson)
    {
        var result = await capability.HandleAsync(JsonDocument.Parse(argumentsJson).RootElement);
        return JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
    }

    [Theory]
    [InlineData(@"{ ""port"": ""ssas.corp.example:2383"" }")]
    [InlineData(@"{ ""port"": ""10.0.0.5:2383"" }")]
    [InlineData(@"{ ""port"": ""Data Source=evil.example;Password=x"" }")]
    [InlineData(@"{ ""port"": ""powerbi://api.powerbi.com/v1.0/myorg/Workspace"" }")]
    public async Task PbiConnect_RefusesRemoteTargets_WithoutTouchingTheConnection(string arguments)
    {
        var (capability, connection) = CreatePbiConnect();

        var json = await Call(capability, arguments);

        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("InvalidPort", json.GetProperty("error").GetProperty("code").GetString());
        connection.VerifySet(c => c.ConnectionString = It.IsAny<string?>(), Times.Never);
        connection.Verify(c => c.TestConnection(), Times.Never);
    }

    [Theory]
    [InlineData(@"{ ""port"": ""12345"" }")]
    [InlineData(@"{ ""port"": 12345 }")]
    [InlineData(@"{ ""port"": ""localhost:12345"" }")]
    public async Task PbiConnect_ConnectsToLocalPort_GivenAsStringOrNumber(string arguments)
    {
        var (capability, connection) = CreatePbiConnect();

        var json = await Call(capability, arguments);

        Assert.True(json.GetProperty("success").GetBoolean());
        connection.VerifySet(c => c.ConnectionString = "localhost:12345", Times.Once);
    }
}
