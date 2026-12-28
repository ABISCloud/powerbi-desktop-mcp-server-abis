using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Culture;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;
using TabularCulture = Microsoft.AnalysisServices.Tabular.Culture;

namespace PbiMcpServer.Tests.Capabilities.Write.Culture;

public class ModelCultureTests
{
    private readonly Mock<IModelOperations> _mockModelOps;
    private readonly Model _model;

    public ModelCultureTests()
    {
        _mockModelOps = new Mock<IModelOperations>();
        _model = new Model();
        _model.Tables.Add(new TabularTable { Name = "Sales" });

        _mockModelOps.Setup(m => m.GetModel()).Returns(_model);
        _mockModelOps.Setup(m => m.RefreshModel());
        _mockModelOps.Setup(m => m.EnsureConnected());
        _mockModelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    // ─── Name properties ────────────────────────────────────────────────────

    [Fact] public void List_Name_IsCorrect() => Assert.Equal("model.cultureList", new ModelCultureList(_mockModelOps.Object).Name);
    [Fact] public void Create_Name_IsCorrect() => Assert.Equal("model.cultureCreate", new ModelCultureCreate(_mockModelOps.Object).Name);
    [Fact] public void Delete_Name_IsCorrect() => Assert.Equal("model.cultureDelete", new ModelCultureDelete(_mockModelOps.Object).Name);

    // ─── List ────────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task List_EmptyModel_ReturnsEmptyList()
    {
        var result = await new ModelCultureList(_mockModelOps.Object).HandleAsync(null);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(0, json.GetProperty("count").GetInt32());
    }

    [Fact(Timeout = 5000)]
    public async Task List_WithCultures_ReturnsAll()
    {
        _model.Cultures.Add(new TabularCulture { Name = "en-US" });
        _model.Cultures.Add(new TabularCulture { Name = "de-DE" });

        var result = await new ModelCultureList(_mockModelOps.Object).HandleAsync(null);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.Equal(2, json.GetProperty("count").GetInt32());
    }

    // ─── Create ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Create_AddsCultureToModel()
    {
        var result = await new ModelCultureCreate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "en-US" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(_model.Cultures.Contains("en-US"));
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task Create_DuplicateCulture_ThrowsInvalidOperationException()
    {
        _model.Cultures.Add(new TabularCulture { Name = "en-US" });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelCultureCreate(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "en-US" }""")));
    }

    [Fact(Timeout = 5000)]
    public async Task Create_MissingName_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => new ModelCultureCreate(_mockModelOps.Object)
                .HandleAsync(Parse("""{}""")));
    }

    // ─── Delete ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Delete_RemovesCulture()
    {
        _model.Cultures.Add(new TabularCulture { Name = "fr-FR" });

        var result = await new ModelCultureDelete(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "fr-FR" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.False(_model.Cultures.Contains("fr-FR"));
    }

    [Fact(Timeout = 5000)]
    public async Task Delete_NotFound_ThrowsInvalidOperationException()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelCultureDelete(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "ghost-XX" }""")));
    }
}
