using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Analysis;

public class ModelHealthTests
{
    private readonly Mock<IModelOperations> _mockModelOps;

    public ModelHealthTests()
    {
        _mockModelOps = new Mock<IModelOperations>();
        _mockModelOps.Setup(m => m.EnsureConnected());
    }

    private ModelHealth BuildCapability(ModelMetadata metadata)
    {
        // TomMetadataProvider.GetModelMetadata is virtual, so Moq can intercept it
        var metaProvider = new Mock<TomMetadataProvider>(MockBehavior.Loose, null!, null, null);
        metaProvider.Setup(p => p.GetModelMetadata(It.IsAny<string?>(), It.IsAny<bool>()))
            .Returns(metadata);

        return new ModelHealth(_mockModelOps.Object, metaProvider.Object);
    }

    private static JsonElement ParseResult(object? result) =>
        JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;

    [Fact]
    public void Name_IsCorrect()
    {
        var meta = new Mock<TomMetadataProvider>(MockBehavior.Loose, null!, null, null);
        Assert.Equal("model.health", new ModelHealth(_mockModelOps.Object, meta.Object).Name);
    }

    [Fact(Timeout = 5000)]
    public async Task EmptyModel_ReturnsHighScore()
    {
        var metadata = new ModelMetadata();
        var result = await BuildCapability(metadata).HandleAsync(null);

        var json = ParseResult(result);
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(json.GetProperty("score").GetInt32() >= 97, "Empty model should score 97+");
    }

    [Fact(Timeout = 5000)]
    public async Task Score_DeductsForMissingDescriptions()
    {
        var metadata = new ModelMetadata
        {
            Tables =
            [
                new TableMetadata
                {
                    Name = "Sales",
                    Columns = Enumerable.Range(1, 50).Select(i => new ColumnMetadata { Name = $"Col{i}", Description = null }).ToList(),
                    Measures = []
                }
            ]
        };

        var result = await BuildCapability(metadata).HandleAsync(null);
        var json = ParseResult(result);
        Assert.True(json.GetProperty("score").GetInt32() < 100, "Missing descriptions should reduce score");
    }

    [Fact(Timeout = 5000)]
    public async Task Score_ReturnsValidGrade()
    {
        var metadata = new ModelMetadata();
        var result = await BuildCapability(metadata).HandleAsync(null);
        var json = ParseResult(result);

        var grade = json.GetProperty("grade").GetString();
        Assert.NotNull(grade);
        var validGrades = new[] { "A+", "A", "A-", "B+", "B", "B-", "C+", "C", "C-", "D", "F" };
        Assert.Contains(grade, validGrades);
    }

    [Fact(Timeout = 5000)]
    public async Task Result_ContainsAllExpectedFields()
    {
        var metadata = new ModelMetadata
        {
            Tables =
            [
                new TableMetadata
                {
                    Name = "Sales",
                    Columns = [new ColumnMetadata { Name = "Amount" }],
                    Measures = [new MeasureMetadata { Name = "Total", Expression = "SUM([Amount])" }]
                }
            ],
            Relationships =
            [
                new RelationshipMetadata { Name = "rel1", IsActive = true, CrossFilterDirection = "SingleDirection" }
            ]
        };

        var result = await BuildCapability(metadata).HandleAsync(null);
        var json = ParseResult(result);

        Assert.True(json.TryGetProperty("score", out _));
        Assert.True(json.TryGetProperty("grade", out _));
        Assert.True(json.TryGetProperty("storage", out _));
        Assert.True(json.TryGetProperty("relationships", out var relProp));
        Assert.True(json.TryGetProperty("objects", out var objProp));
        Assert.True(json.TryGetProperty("recommendations", out _));

        Assert.Equal(1, relProp.GetProperty("total").GetInt32());
        Assert.Equal(1, objProp.GetProperty("tables").GetInt32());
        Assert.Equal(1, objProp.GetProperty("columns").GetInt32());
        Assert.Equal(1, objProp.GetProperty("measures").GetInt32());
    }

    [Fact(Timeout = 5000)]
    public async Task NoMeasures_AddsRecommendation()
    {
        var metadata = new ModelMetadata
        {
            Tables = [new TableMetadata { Name = "Sales", Columns = [new ColumnMetadata { Name = "Amount", Description = "Sales amount" }] }]
        };

        var result = await BuildCapability(metadata).HandleAsync(null);
        var json = ParseResult(result);

        var recommendations = json.GetProperty("recommendations");
        var allRecs = recommendations.EnumerateArray().Select(r => r.GetString()).ToList();
        Assert.Contains(allRecs, r => r != null && r.Contains("measures", StringComparison.OrdinalIgnoreCase));
    }

    [Fact(Timeout = 5000)]
    public async Task Score_NeverBelowZero()
    {
        // Extreme case: 1000 columns with no descriptions = max deduction
        var metadata = new ModelMetadata
        {
            Tables =
            [
                new TableMetadata
                {
                    Name = "Huge",
                    Columns = Enumerable.Range(1, 1000).Select(i => new ColumnMetadata { Name = $"Col{i}" }).ToList()
                }
            ]
        };

        var result = await BuildCapability(metadata).HandleAsync(null);
        var json = ParseResult(result);
        Assert.True(json.GetProperty("score").GetInt32() >= 0, "Score cannot be negative");
    }
}
