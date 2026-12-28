using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using PbiMcpServer.Bootstrap;
using PbiMcpServer.Capabilities;
using Xunit;

namespace PbiMcpServer.Tests.Bootstrap;

/// <summary>
/// The HTTP endpoint is for local tools (abis-core), not for web pages. These tests start the real
/// listener on a free loopback port and check that a request carrying a browser Origin is refused
/// unless that origin was allow-listed.
/// </summary>
[Trait("Category", "Integration")]
public class HttpMcpServerTests
{
    private const string PingBody = @"{""jsonrpc"":""2.0"",""id"":1,""method"":""ping""}";
    private const string EvilOrigin = "https://evil.example";

    private static readonly HttpClient Client = new();

    private static int FreePort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        var port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }

    /// <summary>Counts its calls and returns the text it was given. Needs no model ("abis." name).</summary>
    private sealed class EchoCapability : IMcpCapability
    {
        private int _calls;

        public string Name => "abis.echo";
        public int Calls => _calls;

        public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            var text = parameters is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("text", out var t)
                ? t.GetString()
                : null;
            return Task.FromResult<object?>(new { echo = text });
        }
    }

    private static string EchoBody(string text) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 1, method = "abis.echo", @params = new { text } });

    private static async Task<(HttpMcpServer Server, string BaseUrl)> StartAsync(
        IEnumerable<string>? allowedOrigins = null,
        int maxRequestBodyBytes = HttpMcpServer.DefaultMaxRequestBodyBytes,
        IMcpCapability? capability = null)
    {
        var host = new McpServerHost(new StringReader(""), new StringWriter(), logger: null);
        if (capability != null)
            host.RegisterCapability(capability);
        var port = FreePort();
        var server = new HttpMcpServer(host, port, logger: null, allowedOrigins, maxRequestBodyBytes);
        await server.StartAsync();
        return (server, $"http://127.0.0.1:{port}/");
    }

    private static HttpRequestMessage Post(string url, string body, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (origin != null)
            request.Headers.TryAddWithoutValidation("Origin", origin);
        return request;
    }

    [Fact(Timeout = 10000)]
    public async Task Post_WithoutOrigin_IsServed_AndCarriesNoCorsHeader()
    {
        var (server, url) = await StartAsync();
        using (server)
        {
            using var response = await Client.SendAsync(Post(url, PingBody));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
            var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(JsonValueKind.Object, json.GetProperty("result").ValueKind);
            await server.StopAsync();
        }
    }

    [Theory(Timeout = 10000)]
    [InlineData(EvilOrigin)]
    [InlineData("null")]
    [InlineData("http://localhost:3000")]
    public async Task Post_FromWebOrigin_IsRefused(string origin)
    {
        var (server, url) = await StartAsync();
        using (server)
        {
            using var response = await Client.SendAsync(Post(url, PingBody, origin));

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
            var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            Assert.False(json.TryGetProperty("result", out _));
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Preflight_FromWebOrigin_IsRefused()
    {
        var (server, url) = await StartAsync();
        using (server)
        {
            var preflight = new HttpRequestMessage(HttpMethod.Options, url);
            preflight.Headers.TryAddWithoutValidation("Origin", EvilOrigin);
            preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");
            preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Headers", "content-type");

            using var response = await Client.SendAsync(preflight);

            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Post_FromAllowListedOrigin_IsServed_ForThatOriginOnly()
    {
        const string trusted = "http://localhost:5173";
        var (server, url) = await StartAsync(allowedOrigins: new[] { trusted });
        using (server)
        {
            using var allowed = await Client.SendAsync(Post(url, PingBody, trusted));
            using var refused = await Client.SendAsync(Post(url, PingBody, EvilOrigin));

            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            Assert.Equal(trusted, Assert.Single(allowed.Headers.GetValues("Access-Control-Allow-Origin")));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Health_WithoutOrigin_IsServed()
    {
        var (server, url) = await StartAsync();
        using (server)
        {
            using var response = await Client.GetAsync(url + "health");

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Post_LargerThanLimit_IsRefused()
    {
        var (server, url) = await StartAsync(maxRequestBodyBytes: 64);
        using (server)
        {
            var oversized = @"{""jsonrpc"":""2.0"",""id"":1,""method"":""ping"",""params"":{""pad"":""" + new string('x', 200) + @"""}}";

            using var response = await Client.SendAsync(Post(url, oversized));

            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Post_FromWebOrigin_NeverReachesTheTool()
    {
        var echo = new EchoCapability();
        var (server, url) = await StartAsync(capability: echo);
        using (server)
        {
            using var refused = await Client.SendAsync(Post(url, EchoBody("hello"), EvilOrigin));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Equal(0, echo.Calls);

            // The same request without an Origin is what a local tool sends, and it does run.
            using var served = await Client.SendAsync(Post(url, EchoBody("hello")));
            Assert.Equal(HttpStatusCode.OK, served.StatusCode);
            Assert.Equal(1, echo.Calls);
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Preflight_FromAllowListedOrigin_IsAnswered_ForThatOriginOnly()
    {
        const string trusted = "http://localhost:5173";
        var (server, url) = await StartAsync(allowedOrigins: new[] { trusted });
        using (server)
        {
            var preflight = new HttpRequestMessage(HttpMethod.Options, url);
            preflight.Headers.TryAddWithoutValidation("Origin", trusted);
            preflight.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "POST");

            using var response = await Client.SendAsync(preflight);

            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            Assert.Equal(trusted, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
            // Caches must not hand this answer to a different origin.
            Assert.Contains("Origin", response.Headers.Vary);
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Post_ExactlyAtTheLimit_IsServed()
    {
        var body = EchoBody("fits");
        var echo = new EchoCapability();
        var (server, url) = await StartAsync(maxRequestBodyBytes: Encoding.UTF8.GetByteCount(body), capability: echo);
        using (server)
        {
            using var response = await Client.SendAsync(Post(url, body));

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(1, echo.Calls);
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Post_SentWithoutContentLength_LargerThanLimit_IsRefused()
    {
        // A chunked body announces no length up front, so the limit has to hold while reading.
        var echo = new EchoCapability();
        var (server, url) = await StartAsync(maxRequestBodyBytes: 64, capability: echo);
        using (server)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StreamContent(new MemoryStream(Encoding.UTF8.GetBytes(EchoBody(new string('x', 500)))))
            };
            request.Headers.TransferEncodingChunked = true;

            using var response = await Client.SendAsync(request);

            Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
            Assert.Equal(0, echo.Calls);
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Post_WithNonAsciiText_ReachesTheToolUnchanged()
    {
        const string text = "Umsatz Zürich – 東京 ✓";
        var (server, url) = await StartAsync(capability: new EchoCapability());
        using (server)
        {
            using var response = await Client.SendAsync(Post(url, EchoBody(text)));

            var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
            Assert.Equal(text, json.GetProperty("result").GetProperty("echo").GetString());
            await server.StopAsync();
        }
    }

    [Fact(Timeout = 10000)]
    public async Task Post_WithBrokenJson_IsAParseError_AndTheServerKeepsServing()
    {
        var (server, url) = await StartAsync();
        using (server)
        {
            using var broken = await Client.SendAsync(Post(url, @"{""jsonrpc"":""2.0"",""id"":1,""method"":"));
            var error = JsonDocument.Parse(await broken.Content.ReadAsStringAsync()).RootElement.GetProperty("error");

            Assert.Equal(HttpStatusCode.BadRequest, broken.StatusCode);
            Assert.Equal(-32700, error.GetProperty("code").GetInt32());

            using var next = await Client.SendAsync(Post(url, PingBody));
            Assert.Equal(HttpStatusCode.OK, next.StatusCode);
            await server.StopAsync();
        }
    }

    [Fact]
    public void ParseAllowedOrigins_KeepsExactOrigins_AndDropsWildcardAndNull()
    {
        var origins = HttpMcpServer.ParseAllowedOrigins(" http://localhost:5173/ ; app://abis, *, null ,http://LOCALHOST:5173");

        Assert.Equal(new[] { "http://localhost:5173", "app://abis" }, origins);
        Assert.Empty(HttpMcpServer.ParseAllowedOrigins(null));
        Assert.Empty(HttpMcpServer.ParseAllowedOrigins("  "));
    }
}
