using System.Text.Json;
using PbiMcpServer.Bootstrap;
using PbiMcpServer.Contracts;
using Xunit;

namespace PbiMcpServer.Tests.Bootstrap;

/// <summary>
/// Built-in MCP protocol methods that clients send outside tools/resources.
/// Regression: VS Code logged "Failed to set MCP server log level: MPC -32601: Method not found:
/// logging/setLevel" on every start because initialize advertises the logging capability but the
/// host had no logging/setLevel handler.
/// </summary>
public class McpServerHostProtocolMethodTests
{
    private static McpServerHost CreateHost() =>
        new(new StringReader(""), new StringWriter(), logger: null);

    private static Task<McpResponse> Send(McpServerHost host, string method, string? paramsJson = null) =>
        host.HandleHttpRequestAsync(new McpRequest
        {
            JsonRpc = "2.0",
            Id = 7,
            Method = method,
            Params = paramsJson == null ? null : JsonDocument.Parse(paramsJson).RootElement
        }, CancellationToken.None);

    private static JsonElement Serialize(McpResponse response) =>
        JsonDocument.Parse(JsonSerializer.Serialize(response)).RootElement;

    [Theory(Timeout = 10000)]
    [InlineData("debug")]
    [InlineData("info")]
    [InlineData("warning")]
    [InlineData("error")]
    public async Task LoggingSetLevel_ReturnsEmptyResult(string level)
    {
        var response = await Send(CreateHost(), "logging/setLevel", $@"{{""level"":""{level}""}}");

        Assert.Null(response.Error);
        var json = Serialize(response);
        Assert.Equal(7, json.GetProperty("id").GetInt32());
        Assert.Equal(JsonValueKind.Object, json.GetProperty("result").ValueKind);
        Assert.Empty(json.GetProperty("result").EnumerateObject());
    }

    [Fact(Timeout = 10000)]
    public async Task Ping_ReturnsEmptyResult()
    {
        var response = await Send(CreateHost(), "ping");

        Assert.Null(response.Error);
        var json = Serialize(response);
        Assert.Equal(JsonValueKind.Object, json.GetProperty("result").ValueKind);
        Assert.Empty(json.GetProperty("result").EnumerateObject());
    }

    /// <summary>
    /// The initialize answer is what a client shows as the server's name and version. It used to say
    /// "abis-analyst-architect", version "3.0.0.0", and name another vendor's server.
    /// </summary>
    [Fact(Timeout = 10000)]
    public async Task Initialize_ReportsThisProductsNameAndTheAssemblyVersion()
    {
        var init = Serialize(await Send(CreateHost(), "initialize",
            @"{""protocolVersion"":""2025-06-18"",""capabilities"":{},""clientInfo"":{""name"":""test"",""version"":""1""}}"));
        var info = init.GetProperty("result").GetProperty("serverInfo");

        Assert.Equal("powerbi-desktop-mcp-server-abis", info.GetProperty("name").GetString());
        Assert.Equal("Power BI Desktop MCP Server", info.GetProperty("title").GetString());

        var assemblyVersion = typeof(McpServerHost).Assembly.GetName().Version!;
        Assert.Equal(
            $"{assemblyVersion.Major}.{assemblyVersion.Minor}.{assemblyVersion.Build}",
            info.GetProperty("version").GetString());
        Assert.NotEqual("0.0.0", info.GetProperty("version").GetString());

        Assert.DoesNotContain("Maxim", info.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.False(info.TryGetProperty("complementaryServers", out _));
    }

    [Fact(Timeout = 10000)]
    public async Task AdvertisedLoggingCapability_IsBackedByASetLevelHandler()
    {
        var host = CreateHost();
        var init = Serialize(await Send(host, "initialize",
            @"{""protocolVersion"":""2025-06-18"",""capabilities"":{},""clientInfo"":{""name"":""test"",""version"":""1""}}"));

        if (!init.GetProperty("result").GetProperty("capabilities").TryGetProperty("logging", out _))
            return; // Capability no longer advertised, so clients will not call setLevel.

        var response = await Send(host, "logging/setLevel", @"{""level"":""info""}");
        Assert.Null(response.Error);
    }

    [Fact(Timeout = 10000)]
    public async Task UnknownMethod_StillReturnsMethodNotFound()
    {
        var response = await Send(CreateHost(), "does/notExist");

        Assert.NotNull(response.Error);
        Assert.Equal(-32601, response.Error!.Code);
    }
}
