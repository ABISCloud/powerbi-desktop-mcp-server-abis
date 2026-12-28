using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Models.BestPractices;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Analysis;

public class ModelAnalyzeBestPracticesTests
{
    private static JsonElement ParseResult(object? result) =>
        JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;

    private static Server BuildServerWithDatabase()
    {
        var server = new Server();
        var db = new Database("TestDB");
        db.Model = new Model();
        server.Databases.Add(db);
        return server;
    }

    [Fact]
    public void Name_IsCorrect()
    {
        var conn = new Mock<TomConnectionManager>();
        var rules = new Mock<IDaxBpaRulesService>();
        var cap = new ModelAnalyzeBestPractices(conn.Object, rules.Object, new DaxBpaRuleEvaluator());
        Assert.Equal("model.analyzeBestPractices", cap.Name);
    }

    [Fact]
    public async Task HandleAsync_DoesNotPersistSuggestions_WhenParameterMissing()
    {
        var conn = new Mock<TomConnectionManager>();
        conn.Setup(c => c.GetServer()).Returns(BuildServerWithDatabase());

        var rules = new Mock<IDaxBpaRulesService>();
        rules.Setup(r => r.GetRulesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<DaxBpaRule>());

        var enrich = new Mock<IBpaSuggestionEnrichmentService>();

        var cap = new ModelAnalyzeBestPractices(
            conn.Object,
            rules.Object,
            new DaxBpaRuleEvaluator(),
            enrich.Object);

        var result = await cap.HandleAsync(null);
        var json = ParseResult(result);

        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.False(json.TryGetProperty("suggestions", out _));
        enrich.Verify(e => e.EnrichAsync(It.IsAny<BpaEvaluationResult>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task HandleAsync_PersistsSuggestions_WhenEnabled()
    {
        var conn = new Mock<TomConnectionManager>();
        conn.Setup(c => c.GetServer()).Returns(BuildServerWithDatabase());

        var rules = new Mock<IDaxBpaRulesService>();
        rules.Setup(r => r.GetRulesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<DaxBpaRule>());

        var enrich = new Mock<IBpaSuggestionEnrichmentService>();
        enrich.Setup(e => e.EnrichAsync(It.IsAny<BpaEvaluationResult>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new BpaSuggestionEnrichmentResult
            {
                Success = true,
                EnrichedCount = 4,
                SkippedCount = 1,
                WorkspaceId = "ws-1",
                GraphId = "g-1"
            });

        var cap = new ModelAnalyzeBestPractices(
            conn.Object,
            rules.Object,
            new DaxBpaRuleEvaluator(),
            enrich.Object);

        var parameters = JsonDocument.Parse("{\"persist_suggestions\":true}").RootElement;
        var result = await cap.HandleAsync(parameters);
        var json = ParseResult(result);

        Assert.True(json.TryGetProperty("suggestions", out var suggestions));
        Assert.True(suggestions.GetProperty("suggestions_persisted").GetBoolean());
        Assert.Equal(4, suggestions.GetProperty("enriched").GetInt32());
        Assert.Equal(1, suggestions.GetProperty("skipped").GetInt32());
        enrich.Verify(e => e.EnrichAsync(It.IsAny<BpaEvaluationResult>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task HandleAsync_ReturnsReason_WhenPersistEnabledButServiceUnavailable()
    {
        var conn = new Mock<TomConnectionManager>();
        conn.Setup(c => c.GetServer()).Returns(BuildServerWithDatabase());

        var rules = new Mock<IDaxBpaRulesService>();
        rules.Setup(r => r.GetRulesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<DaxBpaRule>());

        var cap = new ModelAnalyzeBestPractices(
            conn.Object,
            rules.Object,
            new DaxBpaRuleEvaluator(),
            null);

        var parameters = JsonDocument.Parse("{\"persist_suggestions\":true}").RootElement;
        var result = await cap.HandleAsync(parameters);
        var json = ParseResult(result);

        Assert.True(json.TryGetProperty("suggestions", out var suggestions));
        Assert.False(suggestions.GetProperty("suggestions_persisted").GetBoolean());
        Assert.Contains("bridge is unavailable", suggestions.GetProperty("reason").GetString()!, StringComparison.OrdinalIgnoreCase);
    }
}
