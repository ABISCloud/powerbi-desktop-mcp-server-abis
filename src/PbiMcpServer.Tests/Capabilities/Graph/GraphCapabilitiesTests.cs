using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using PbiMcpServer.Capabilities.Crystal;
using PbiMcpServer.Capabilities.Graph;
using PbiMcpServer.Services.Crystal;
using PbiMcpServer.Services.Graph;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Graph;

public class GraphCapabilitiesTests
{
    private readonly GraphHintCatalog _hintCatalog = new();
    private readonly GraphInferenceService _inferenceService = new(new JsonTreeWalker(), new HintEngine());

    [Fact(Timeout = 10000)]
    public async Task GraphInfer_CrystalSample_ResolvesReferencesAndCounts()
    {
        var capability = new GraphInfer(_inferenceService, _hintCatalog);
        var sampleJson = ReadSampleJson();
        var parameters = JsonSerializer.SerializeToElement(new
        {
            json = sampleJson,
            hintsName = "crystal-rpt-v1",
            rootIdentity = "sample-rpt"
        });

        var resultObj = await capability.HandleAsync(parameters);
        var result = Assert.IsType<GraphResult>(resultObj);

        Assert.True(result.Stats.NodeCount > 0);
        Assert.True(result.Stats.EdgeCount > 0);
        Assert.Equal(result.Stats.NodeCount, result.Nodes.Length);
        Assert.Equal(result.Stats.EdgeCount, result.Edges.Length);
        Assert.Contains(result.Edges, e => e.Relationship == "REFERENCES_FIELD" && e.EdgeKind == "crossref");
    }

    [Fact(Timeout = 10000)]
    public async Task GraphInfer_IsDeterministicAcrossConsecutiveRuns()
    {
        var capability = new GraphInfer(_inferenceService, _hintCatalog);
        var sampleJson = ReadSampleJson();
        var parameters = JsonSerializer.SerializeToElement(new
        {
            json = sampleJson,
            hintsName = "crystal-rpt-v1",
            rootIdentity = "sample-rpt"
        });

        var first = Assert.IsType<GraphResult>(await capability.HandleAsync(parameters));
        var second = Assert.IsType<GraphResult>(await capability.HandleAsync(parameters));

        var firstJson = JsonSerializer.Serialize(first);
        var secondJson = JsonSerializer.Serialize(second);
        Assert.Equal(firstJson, secondJson);
    }

    [Fact(Timeout = 10000)]
    public async Task CrystalToGraph_MockSidecar_MatchesGraphInferOnSameJson()
    {
        var sampleJson = ReadSampleJson();
        var sampleRaw = sampleJson.GetRawText();

        var handler = new StubHandler(_ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(sampleRaw, Encoding.UTF8, "application/json")
        }));
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://127.0.0.1:5180")
        };

        var crystalClient = new CrystalSidecarClient(httpClient);
        var toGraph = new CrystalToGraph(crystalClient, _inferenceService, _hintCatalog);
        var infer = new GraphInfer(_inferenceService, _hintCatalog);

        var filePath = @"C:\Reports\Sales by Region.rpt";
        var toGraphResult = Assert.IsType<GraphResult>(await toGraph.HandleAsync(JsonSerializer.SerializeToElement(new
        {
            filePath
        })));
        var inferResult = Assert.IsType<GraphResult>(await infer.HandleAsync(JsonSerializer.SerializeToElement(new
        {
            json = sampleJson,
            hintsName = "crystal-rpt-v1",
            rootIdentity = filePath
        })));

        Assert.Equal(JsonSerializer.Serialize(inferResult), JsonSerializer.Serialize(toGraphResult));
    }

    [Fact(Timeout = 10000)]
    public async Task GraphInfer_ResultSurvivesAJsonRoundTrip()
    {
        var capability = new GraphInfer(_inferenceService, _hintCatalog);
        var sampleJson = ReadSampleJson();
        var parameters = JsonSerializer.SerializeToElement(new
        {
            json = sampleJson,
            hintsName = "crystal-rpt-v1",
            rootIdentity = "Sales by Region.rpt"
        });

        var resultObj = await capability.HandleAsync(parameters);
        var result = Assert.IsType<GraphResult>(resultObj);

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = document.RootElement;
        Assert.Equal(result.Stats.NodeCount, root.GetProperty("Nodes").GetArrayLength());
        Assert.Equal(result.Stats.EdgeCount, root.GetProperty("Edges").GetArrayLength());
    }

    private static JsonElement ReadSampleJson()
    {
        var path = Path.Combine(
            AppContext.BaseDirectory, "Capabilities", "Graph", "Fixtures", "crystal_report_sample.json");
        var json = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, Task<HttpResponseMessage>> _handler;

        public StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => _handler(request);
    }
}
