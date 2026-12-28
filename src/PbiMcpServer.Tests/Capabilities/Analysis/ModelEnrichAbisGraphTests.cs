using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Models.Abis;
using PbiMcpServer.Services.Abis;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Analysis;

public class ModelEnrichAbisGraphTests
{
    private static JsonElement ParseResult(object? result) =>
        JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;

    [Fact]
    public void Name_IsCorrect()
    {
        var service = new Mock<IAbisGraphAnalyticsEnrichmentService>();
        var cap = new ModelEnrichAbisGraph(service.Object);
        Assert.Equal("model.enrichAbisGraph", cap.Name);
    }

    [Fact]
    public async Task HandleAsync_UsesDefaultIncludes_WhenNoParameters()
    {
        var service = new Mock<IAbisGraphAnalyticsEnrichmentService>();
        AbisGraphEnrichmentOptions? captured = null;

        service.Setup(s => s.RunAsync(It.IsAny<AbisGraphEnrichmentOptions>(), It.IsAny<CancellationToken>()))
            .Callback<AbisGraphEnrichmentOptions, CancellationToken>((o, _) => captured = o)
            .ReturnsAsync(new AbisGraphEnrichmentRunResult
            {
                Success = true,
                WorkspaceId = "ws-1",
                GraphId = "g-1",
                EnrichmentsWritten = 2
            });

        var cap = new ModelEnrichAbisGraph(service.Object);
        var result = await cap.HandleAsync(null);
        var json = ParseResult(result);

        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(2, json.GetProperty("enrichments_written").GetInt32());
        Assert.NotNull(captured);
        Assert.Contains("model_summary", captured!.Includes);
        Assert.Contains("dmv_table_stats", captured.Includes);
        Assert.Contains("dmv_column_stats", captured.Includes);
        Assert.Contains("classifications", captured.Includes);
        Assert.Contains("descriptions", captured.Includes);
        Assert.DoesNotContain("bpa_violations", captured.Includes);
        Assert.Contains("dax_distinct_samples", captured.Includes);
        Assert.Contains("measure_scalar_values", captured.Includes);
    }

    [Fact]
    public async Task HandleAsync_ParsesAndClampsOptions()
    {
        var service = new Mock<IAbisGraphAnalyticsEnrichmentService>();
        AbisGraphEnrichmentOptions? captured = null;

        service.Setup(s => s.RunAsync(It.IsAny<AbisGraphEnrichmentOptions>(), It.IsAny<CancellationToken>()))
            .Callback<AbisGraphEnrichmentOptions, CancellationToken>((o, _) => captured = o)
            .ReturnsAsync(new AbisGraphEnrichmentRunResult { Success = true });

        var cap = new ModelEnrichAbisGraph(service.Object);
        var parameters = JsonDocument.Parse(
            """
            {
              "includes": ["dmv_table_stats", "measure_scalar_values"],
              "max_distinct_columns_total": 9999,
              "distinct_values_per_column": 9999,
              "max_measures_scalar": 9999,
              "max_column_dmv_nodes": 999999
            }
            """).RootElement;

        var result = await cap.HandleAsync(parameters);
        var json = ParseResult(result);

        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.NotNull(captured);
        Assert.Equal(2, captured!.Includes.Count);
        Assert.Contains("dmv_table_stats", captured.Includes);
        Assert.Contains("measure_scalar_values", captured.Includes);
        Assert.Equal(5000, captured.MaxDistinctColumnsTotal);
        Assert.Equal(500, captured.DistinctValuesPerColumn);
        Assert.Equal(200, captured.MaxMeasuresScalar);
        Assert.Equal(2000, captured.MaxColumnDmvNodes);
    }

    [Fact]
    public async Task HandleAsync_ReturnsFailure_WhenServiceReturnsError()
    {
        var service = new Mock<IAbisGraphAnalyticsEnrichmentService>();
        service.Setup(s => s.RunAsync(It.IsAny<AbisGraphEnrichmentOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AbisGraphEnrichmentRunResult
            {
                Success = false,
                Error = "ABIS workspace context unavailable: missing workspace"
            });

        var cap = new ModelEnrichAbisGraph(service.Object);
        var result = await cap.HandleAsync(null);
        var json = ParseResult(result);

        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("AbisWorkspaceContextMissing", json.GetProperty("errorType").GetString());
        Assert.Equal(
            "ABIS workspace context unavailable: missing workspace",
            json.GetProperty("error").GetString());
        Assert.Contains("abis_list_workspaces", json.GetProperty("required_action").GetString()!, StringComparison.OrdinalIgnoreCase);
    }
}
