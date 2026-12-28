using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Moq;
using PbiMcpServer.Models.BestPractices;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Documentation;
using Xunit;

namespace PbiMcpServer.Tests.Services.BestPractices;

public class BpaSuggestionEnrichmentServiceTests
{
    private static BpaEvaluationResult BuildBpaResult(int violations)
    {
        var list = new List<BpaViolation>();
        for (var i = 0; i < violations; i++)
        {
            list.Add(new BpaViolation
            {
                RuleId = $"RULE_{i}",
                RuleName = $"Rule {i}",
                Category = "Performance",
                Severity = 3,
                ObjectType = "Column",
                ObjectName = $"Col_{i}",
                Description = "Test violation"
            });
        }

        return new BpaEvaluationResult
        {
            QualityScore = 80,
            Grade = "B",
            TotalViolations = list.Count,
            RulesEvaluated = 10,
            RulesSkipped = 0,
            Violations = list
        };
    }

    private static WorkspaceContext BuildContext() =>
        new()
        {
            WorkspaceId = "ws-1",
            GraphId = "graph-1",
            WorkspaceName = "Test Workspace"
        };

    private static BpaEvaluationResult BuildRelationshipBpaResult() =>
        new()
        {
            QualityScore = 80,
            Grade = "B",
            TotalViolations = 1,
            RulesEvaluated = 10,
            RulesSkipped = 0,
            Violations = new[]
            {
                new BpaViolation
                {
                    RuleId = "REL_RULE_1",
                    RuleName = "Relationship Rule",
                    Category = "Modeling",
                    Severity = 4,
                    ObjectType = "Relationship",
                    ObjectName = "Orders[ProductId] → Products[ProductId]",
                    Description = "Relationship test violation"
                }
            }
        };

    [Fact]
    public async Task EnrichAsync_ReturnsSuccess_WhenNoViolations()
    {
        var bridge = new Mock<AbisBridgeClient>(new HttpClient(), null, null);
        var context = new Mock<IWorkspaceContextResolver>();
        var service = new BpaSuggestionEnrichmentService(bridge.Object, context.Object);

        var result = await service.EnrichAsync(BuildBpaResult(0));

        Assert.True(result.Success);
        Assert.Equal(0, result.EnrichedCount);
        Assert.Equal(0, result.SkippedCount);
        bridge.Verify(b => b.QueryGraphAsync(It.IsAny<AbisGraphQueryRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task EnrichAsync_ReturnsError_WhenContextUnavailable()
    {
        var bridge = new Mock<AbisBridgeClient>(new HttpClient(), null, null);
        var context = new Mock<IWorkspaceContextResolver>();
        context
            .Setup(c => c.GetFullContextAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Context missing"));

        var service = new BpaSuggestionEnrichmentService(bridge.Object, context.Object);
        var result = await service.EnrichAsync(BuildBpaResult(1));

        Assert.False(result.Success);
        Assert.Contains("workspace context unavailable", result.Error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task EnrichAsync_WritesEnrichments_ForResolvedNodes()
    {
        var bridge = new Mock<AbisBridgeClient>(new HttpClient(), null, null);
        var context = new Mock<IWorkspaceContextResolver>();
        context.Setup(c => c.GetFullContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(BuildContext());

        bridge
            .Setup(b => b.QueryGraphAsync(It.IsAny<AbisGraphQueryRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbisGraphQueryResult
            {
                Success = true,
                Data = JsonNode.Parse("{\"nodes\":[{\"id\":\"node-1\"}]}")
            });

        bridge
            .Setup(b => b.EnrichGraphNodesWriteAsync(It.IsAny<AbisGraphEnrichRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbisGraphQueryResult { Success = true, Data = JsonNode.Parse("{\"ok\":true}") });

        var service = new BpaSuggestionEnrichmentService(bridge.Object, context.Object);
        var result = await service.EnrichAsync(BuildBpaResult(2));

        Assert.True(result.Success);
        Assert.Equal(2, result.EnrichedCount);
        Assert.Equal(0, result.SkippedCount);
        bridge.Verify(
            b => b.EnrichGraphNodesWriteAsync(
                It.Is<AbisGraphEnrichRequest>(r => r.Enrichments.Count == 2 && r.WorkspaceId == "ws-1"),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task EnrichAsync_SkipsViolations_WhenNodeResolutionFails()
    {
        var bridge = new Mock<AbisBridgeClient>(new HttpClient(), null, null);
        var context = new Mock<IWorkspaceContextResolver>();
        context.Setup(c => c.GetFullContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(BuildContext());

        bridge
            .Setup(b => b.QueryGraphAsync(It.IsAny<AbisGraphQueryRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbisGraphQueryResult { Success = true, Data = JsonNode.Parse("{\"nodes\":[]}") });

        var service = new BpaSuggestionEnrichmentService(bridge.Object, context.Object);
        var result = await service.EnrichAsync(BuildBpaResult(2));

        Assert.True(result.Success);
        Assert.Equal(0, result.EnrichedCount);
        Assert.Equal(2, result.SkippedCount);
        bridge.Verify(b => b.EnrichGraphNodesWriteAsync(It.IsAny<AbisGraphEnrichRequest>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task EnrichAsync_BatchesRequests_WhenMoreThan100Enrichments()
    {
        var bridge = new Mock<AbisBridgeClient>(new HttpClient(), null, null);
        var context = new Mock<IWorkspaceContextResolver>();
        context.Setup(c => c.GetFullContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(BuildContext());

        bridge
            .Setup(b => b.QueryGraphAsync(It.IsAny<AbisGraphQueryRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((AbisGraphQueryRequest request, CancellationToken _) =>
            {
                var objectName = request.PropertyFilters?.FirstOrDefault()?.Value ?? "x";
                return new AbisGraphQueryResult
                {
                    Success = true,
                    Data = JsonNode.Parse($"{{\"nodes\":[{{\"id\":\"node-{objectName}\"}}]}}")
                };
            });

        bridge
            .Setup(b => b.EnrichGraphNodesWriteAsync(It.IsAny<AbisGraphEnrichRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbisGraphQueryResult { Success = true, Data = JsonNode.Parse("{\"ok\":true}") });

        var service = new BpaSuggestionEnrichmentService(bridge.Object, context.Object);
        var result = await service.EnrichAsync(BuildBpaResult(205));

        Assert.True(result.Success);
        Assert.Equal(205, result.EnrichedCount);
        bridge.Verify(b => b.EnrichGraphNodesWriteAsync(It.IsAny<AbisGraphEnrichRequest>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task EnrichAsync_WritesEdgeEnrichments_ForRelationshipViolations()
    {
        var bridge = new Mock<AbisBridgeClient>(new HttpClient(), null, null);
        var context = new Mock<IWorkspaceContextResolver>();
        context.Setup(c => c.GetFullContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(BuildContext());

        bridge
            .Setup(b => b.QueryGraphAsync(
                It.Is<AbisGraphQueryRequest>(r => r.EntityType == "edge" && r.EdgeType == "relationship"),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbisGraphQueryResult
            {
                Success = true,
                Data = JsonNode.Parse("{\"edges\":[{\"id\":\"edge-1\"}]}")
            });

        bridge
            .Setup(b => b.EnrichGraphNodesWriteAsync(It.IsAny<AbisGraphEnrichRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbisGraphQueryResult { Success = true, Data = JsonNode.Parse("{\"ok\":true}") });

        var service = new BpaSuggestionEnrichmentService(bridge.Object, context.Object);
        var result = await service.EnrichAsync(BuildRelationshipBpaResult());

        Assert.True(result.Success);
        Assert.Equal(1, result.EnrichedCount);
        Assert.Equal(0, result.SkippedCount);
        bridge.Verify(b => b.EnrichGraphNodesWriteAsync(
            It.Is<AbisGraphEnrichRequest>(r =>
                r.Enrichments.Count == 1 &&
                r.Enrichments[0].EntityType == "edge" &&
                r.Enrichments[0].EntityId == "edge-1"),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
