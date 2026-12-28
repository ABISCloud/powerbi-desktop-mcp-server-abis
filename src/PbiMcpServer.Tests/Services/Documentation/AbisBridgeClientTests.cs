using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Services.Documentation;
using Xunit;

namespace PbiMcpServer.Tests.Services.Documentation;

public class AbisBridgeClientTests
{
    [Fact]
    public async Task GetSliceAsync_WithFormat_SendsJsonPayloadAndContentType()
    {
        // Arrange
        var response = BuildResponse("{\"success\":true,\"data\":{\"foo\":\"bar\"}}", HttpStatusCode.OK);
        var handler = new RecordingHandler(response);
        var client = CreateClient(handler);
        var sut = new AbisBridgeClient(client);

        // Act
        var result = await sut.GetSliceAsync("workspace", "toon");

        // Assert
        Assert.True(result.Success);
        Assert.Equal("application/json", handler.LastContentType);

        using var doc = JsonDocument.Parse(handler.LastContent!);
        Assert.Equal("workspace", doc.RootElement.GetProperty("sliceName").GetString());
        Assert.Equal("toon", doc.RootElement.GetProperty("format").GetString());
    }

    [Fact]
    public async Task GetSliceAsync_WithNullFormat_StillSendsFormatProperty()
    {
        // Arrange
        var response = BuildResponse("{\"success\":true,\"data\":{}}", HttpStatusCode.OK);
        var handler = new RecordingHandler(response);
        var client = CreateClient(handler);
        var sut = new AbisBridgeClient(client);

        // Act
        var result = await sut.GetSliceAsync("sliceIndex", null);

        // Assert
        Assert.True(result.Success);
        using var doc = JsonDocument.Parse(handler.LastContent!);
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("format").ValueKind);
    }

    [Fact]
    public async Task GetSliceAsync_WhenLocked_ReturnsLockedWithWarning()
    {
        // Arrange
        var response = BuildResponse("{\"success\":false,\"data\":{\"disabledByTokenLimit\":true}}", HttpStatusCode.Locked);
        var handler = new RecordingHandler(response);
        var client = CreateClient(handler);
        var sut = new AbisBridgeClient(client);

        // Act
        var result = await sut.GetSliceAsync("nodeEdgeRules");

        // Assert
        Assert.False(result.Success);
        Assert.True(result.Locked);
        Assert.Contains("locked", result.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.Equal((int)HttpStatusCode.Locked, result.StatusCode);
    }

    [Fact]
    public async Task CheckHealthAsync_WhenOk_ReturnsSuccess()
    {
        // Arrange
        // CheckHealthAsync makes a GET to /health, then calls GetSliceAsync("toonReport") to validate readiness
        var healthResponse = BuildResponse("{}", HttpStatusCode.OK);
        var toonReportResponse = BuildResponse("{\"success\":true,\"data\":{\"byWorkspace\":{\"ws-1\":{\"pages\":[]}},\"currentWorkspaceId\":\"ws-1\"}}", HttpStatusCode.OK);
        var handler = new SequentialResponseHandler(healthResponse, toonReportResponse);
        var client = CreateClient(handler);
        var sut = new AbisBridgeClient(client);

        // Act
        var result = await sut.CheckHealthAsync(CancellationToken.None);

        // Assert
        Assert.True(result.Success, $"Health check failed: {result.Message}");
        Assert.Equal((int)HttpStatusCode.OK, result.StatusCode);
    }

    private static HttpClient CreateClient(HttpMessageHandler handler)
    {
        return new HttpClient(handler)
        {
            BaseAddress = new Uri(AutodocConstants.AbisBridgeUrl),
            Timeout = AutodocConstants.BridgeHttpTimeout
        };
    }

    private static HttpResponseMessage BuildResponse(string content, HttpStatusCode statusCode)
    {
        return new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json")
        };
    }

    private class RecordingHandler : HttpMessageHandler
    {
        private readonly HttpResponseMessage _response;

        public RecordingHandler(HttpResponseMessage response)
        {
            _response = response;
        }

        public string? LastContent { get; private set; }
        public string? LastContentType { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastContentType = request.Content?.Headers.ContentType?.MediaType;
            LastContent = request.Content == null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return _response;
        }
    }

    private class SequentialResponseHandler : HttpMessageHandler
    {
        private readonly Queue<HttpResponseMessage> _responses;

        public SequentialResponseHandler(params HttpResponseMessage[] responses)
        {
            _responses = new Queue<HttpResponseMessage>(responses);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (_responses.Count == 0)
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            return Task.FromResult(_responses.Dequeue());
        }
    }
}
