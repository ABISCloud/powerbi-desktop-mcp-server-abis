using System.Text.Json;
using Moq;
using PbiMcpServer.Bootstrap;
using PbiMcpServer.Capabilities;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Bootstrap;

/// <summary>
/// Unit tests for the layered auto-connect strategy in McpServerHost.
/// Covers: no config, stale cached port, live cached port, and port-discovery fallback.
/// </summary>
public class McpServerHostAutoConnectTests : IDisposable
{
    private readonly string _tempDir;

    public McpServerHostAutoConnectTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "mcp_autoconnect_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private PbiAgentConfigService CreateConfigService() =>
        new(logger: null, baseMetafilesPathOverride: _tempDir);

    private void WriteConfig(string workspaceId, string port)
    {
        var wsDir = Path.Combine(_tempDir, workspaceId);
        Directory.CreateDirectory(wsDir);
        File.WriteAllText(Path.Combine(wsDir, ".pbiagent-config.json"), $@"{{
  ""version"": ""1.0.0"",
  ""workspaceId"": ""{workspaceId}"",
  ""powerBi"": {{ ""port"": ""{port}"", ""databaseId"": ""db-test"" }}
}}");
    }

    /// <summary>
    /// Creates an McpRequest for tools/call and dispatches it via HandleHttpRequestAsync.
    /// Uses the external tool name (e.g. "run_dax") which the ToolMetadataService maps to
    /// the internal capability name ("model.runDax").
    /// </summary>
    private async Task<McpResponse> Dispatch(
        Mock<TomConnectionManager> connMgr,
        PbiAgentConfigService configService,
        string externalToolName = "run_dax",
        string internalCapabilityName = "model.runDax",
        Mock<PortDiscoveryService>? portDiscovery = null)
    {
        var inputReader = new StringReader("");
        var outputWriter = new StringWriter();

        var host = new McpServerHost(
            inputReader,
            outputWriter,
            logger: null,
            connectionManager: connMgr.Object,
            portDiscovery: portDiscovery?.Object,
            agentConfigService: configService);

        // Register a stub for the capability being invoked (using internal capability name)
        var mockCap = new Mock<IMcpCapability>();
        mockCap.Setup(c => c.Name).Returns(internalCapabilityName);
        mockCap
            .Setup(c => c.HandleAsync(It.IsAny<JsonElement?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new { success = true });
        host.RegisterCapability(mockCap.Object);

        var request = new McpRequest
        {
            JsonRpc = "2.0",
            Id = 1,
            Method = "tools/call",
            Params = JsonDocument.Parse($@"{{""name"":""{externalToolName}"",""arguments"":{{}}}}").RootElement
        };

        return await host.HandleHttpRequestAsync(request, CancellationToken.None);
    }

    // ── No config, TestConnection returns false ─────────────────────────────

    [Fact(Timeout = 10000)]
    public async Task ConnectionError_ShouldSuggestPbiAgent000_WhenNoConfigAndNoConnection()
    {
        var connMgr = new Mock<TomConnectionManager>(MockBehavior.Loose);
        connMgr.Setup(m => m.TestConnection()).Returns(false);

        var response = await Dispatch(connMgr, CreateConfigService(), "run_dax", "model.runDax");

        Assert.NotNull(response.Error);
        var message = response.Error!.Message;
        Assert.Contains("PBIAGENT#000", message);
        // connect_model is a removed/deprecated tool name (see MCP_LIVE_MODEL_AUDIT.md, finding L1) --
        // this guidance must point at the real, callable replacement instead.
        Assert.Contains("pbi_connect", message);
        // A user without ABIS reads this too: the plain step comes first, the ABIS bootstrap after it.
        Assert.StartsWith("No Power BI Desktop model is connected. Open a .pbix file", message);
        Assert.True(message.IndexOf("pbi_connect", StringComparison.Ordinal) < message.IndexOf("PBIAGENT#000", StringComparison.Ordinal));
        Assert.DoesNotContain(".pbiagent-config.json", message);
    }

    [Fact(Timeout = 10000)]
    public async Task ConnectionError_Data_ShouldIndicateNoCachedConfig_WhenNoConfigExists()
    {
        var connMgr = new Mock<TomConnectionManager>(MockBehavior.Loose);
        connMgr.Setup(m => m.TestConnection()).Returns(false);

        var response = await Dispatch(connMgr, CreateConfigService(), "run_dax", "model.runDax");

        Assert.NotNull(response.Error);
        using var dataDoc = JsonDocument.Parse(JsonSerializer.Serialize(response.Error!.Data));
        var data = dataDoc.RootElement;
        Assert.False(data.GetProperty("hasCachedConfig").GetBoolean());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("cachedPort").ValueKind);
    }

    // ── Stale cached config (port registered but TestConnection returns false) ─

    [Fact(Timeout = 10000)]
    public async Task ConnectionError_ShouldMentionCachedPort_WhenConfigExistsButPortStale()
    {
        WriteConfig("ws-stale", "52963");

        var connMgr = new Mock<TomConnectionManager>(MockBehavior.Loose);
        connMgr.Setup(m => m.TestConnection()).Returns(false);

        var response = await Dispatch(connMgr, CreateConfigService(), "run_dax", "model.runDax");

        Assert.NotNull(response.Error);
        var message = response.Error!.Message;
        Assert.Contains("52963", message);
        Assert.Contains("rediscover", message);
    }

    [Fact(Timeout = 10000)]
    public async Task ConnectionError_Data_ShouldIndicateCachedConfig_WhenPortStale()
    {
        WriteConfig("ws-stale2", "12345");

        var connMgr = new Mock<TomConnectionManager>(MockBehavior.Loose);
        connMgr.Setup(m => m.TestConnection()).Returns(false);

        var response = await Dispatch(connMgr, CreateConfigService(), "pbi_profile_columns", "model.profileColumns");

        Assert.NotNull(response.Error);
        using var dataDoc = JsonDocument.Parse(JsonSerializer.Serialize(response.Error!.Data));
        var data = dataDoc.RootElement;
        Assert.True(data.GetProperty("hasCachedConfig").GetBoolean());
        Assert.Equal("12345", data.GetProperty("cachedPort").GetString());
    }

    // ── Live cached config (TestConnection returns true after setting port) ─

    [Fact(Timeout = 10000)]
    public async Task AutoConnect_ShouldSucceed_WhenCachedPortIsLive()
    {
        WriteConfig("ws-live", "55123");

        var connMgr = new Mock<TomConnectionManager>(MockBehavior.Loose);
        // First call: not connected; after ConnectionString is set to cached port → live
        var callCount = 0;
        connMgr.Setup(m => m.TestConnection()).Returns(() =>
        {
            callCount++;
            return callCount > 1; // First call (initial check) false, second call (after set) true
        });

        var response = await Dispatch(connMgr, CreateConfigService(), "run_dax", "model.runDax");

        Assert.Null(response.Error);
        connMgr.VerifySet(m => m.ConnectionString = "localhost:55123", Times.AtLeastOnce());
    }

    // ── Port-discovery fallback (cached port stale, discovery finds one) ───

    [Fact(Timeout = 10000)]
    public async Task AutoConnect_ShouldFallBackToPortDiscovery_WhenCachedPortStale()
    {
        WriteConfig("ws-fallback", "99999");

        var connMgr = new Mock<TomConnectionManager>(MockBehavior.Loose);
        var connStrSet = false;
        connMgr.SetupSet(m => m.ConnectionString = It.IsAny<string?>()).Callback<string?>(v =>
        {
            connStrSet = v?.Contains("60001") == true;
        });
        connMgr.Setup(m => m.TestConnection()).Returns(() => connStrSet);

        var portDiscovery = new Mock<PortDiscoveryService>(null, null);
        portDiscovery.Setup(p => p.DiscoverPort()).Returns("60001");

        var response = await Dispatch(connMgr, CreateConfigService(), "run_dax", "model.runDax",
            portDiscovery: portDiscovery);

        Assert.Null(response.Error);
        connMgr.VerifySet(m => m.ConnectionString = "localhost:60001", Times.AtLeastOnce());
    }

    // ── No connection manager → no auto-connect guard, capability runs ─────

    [Fact(Timeout = 10000)]
    public async Task NoAutoConnect_WhenConnectionManagerIsNull()
    {
        var inputReader = new StringReader("");
        var outputWriter = new StringWriter();

        var host = new McpServerHost(
            inputReader, outputWriter,
            logger: null,
            connectionManager: null,
            agentConfigService: CreateConfigService());

        var mockCap = new Mock<IMcpCapability>();
        mockCap.Setup(c => c.Name).Returns("model.runDax");
        mockCap
            .Setup(c => c.HandleAsync(It.IsAny<JsonElement?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new { success = true });
        host.RegisterCapability(mockCap.Object);

        var request = new McpRequest
        {
            JsonRpc = "2.0",
            Id = 1,
            Method = "tools/call",
            // Use the external tool name "run_dax" (mapped by ToolMetadataService)
            Params = JsonDocument.Parse(@"{""name"":""run_dax"",""arguments"":{}}").RootElement
        };

        var response = await host.HandleHttpRequestAsync(request, CancellationToken.None);

        // Without a connection manager the auto-connect guard is skipped entirely
        Assert.Null(response.Error);
    }
}
