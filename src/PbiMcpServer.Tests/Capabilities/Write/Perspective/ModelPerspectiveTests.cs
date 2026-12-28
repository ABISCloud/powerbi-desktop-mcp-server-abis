using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Perspective;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;

namespace PbiMcpServer.Tests.Capabilities.Write.Perspective;

public class ModelPerspectiveTests
{
    private readonly Mock<IModelOperations> _mockModelOps;
    private readonly Model _model;

    public ModelPerspectiveTests()
    {
        _mockModelOps = new Mock<IModelOperations>();
        _model = new Model();
        _model.Tables.Add(new TabularTable { Name = "Sales" });
        _model.Tables.Add(new TabularTable { Name = "Customers" });

        _mockModelOps.Setup(m => m.GetModel()).Returns(_model);
        _mockModelOps.Setup(m => m.RefreshModel());
        _mockModelOps.Setup(m => m.EnsureConnected());
        _mockModelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    // ─── Name properties ────────────────────────────────────────────────────

    [Fact] public void List_Name_IsCorrect() => Assert.Equal("model.perspectiveList", new ModelPerspectiveList(_mockModelOps.Object).Name);
    [Fact] public void Create_Name_IsCorrect() => Assert.Equal("model.perspectiveCreate", new ModelPerspectiveCreate(_mockModelOps.Object).Name);
    [Fact] public void Delete_Name_IsCorrect() => Assert.Equal("model.perspectiveDelete", new ModelPerspectiveDelete(_mockModelOps.Object).Name);
    [Fact] public void Update_Name_IsCorrect() => Assert.Equal("model.perspectiveUpdate", new ModelPerspectiveUpdate(_mockModelOps.Object).Name);
    [Fact] public void AddMembers_Name_IsCorrect() => Assert.Equal("model.perspectiveAddMembers", new ModelPerspectiveAddMembers(_mockModelOps.Object).Name);
    [Fact] public void RemoveMembers_Name_IsCorrect() => Assert.Equal("model.perspectiveRemoveMembers", new ModelPerspectiveRemoveMembers(_mockModelOps.Object).Name);

    // ─── List ────────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task List_EmptyModel_ReturnsEmptyList()
    {
        var result = await new ModelPerspectiveList(_mockModelOps.Object).HandleAsync(null);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(0, json.GetProperty("count").GetInt32());
    }

    [Fact(Timeout = 5000)]
    public async Task List_WithPerspectives_ReturnsAll()
    {
        _model.Perspectives.Add(new Microsoft.AnalysisServices.Tabular.Perspective { Name = "Finance" });
        _model.Perspectives.Add(new Microsoft.AnalysisServices.Tabular.Perspective { Name = "Operations" });

        var result = await new ModelPerspectiveList(_mockModelOps.Object).HandleAsync(null);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.Equal(2, json.GetProperty("count").GetInt32());
    }

    // ─── Create ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Create_AddsPerspectiveToModel()
    {
        var result = await new ModelPerspectiveCreate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "Finance" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(_model.Perspectives.Contains("Finance"));
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task Create_WithDescription_SetsDescription()
    {
        await new ModelPerspectiveCreate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "HR", "description": "Human Resources view" }"""));

        Assert.Equal("Human Resources view", _model.Perspectives["HR"].Description);
    }

    [Fact(Timeout = 5000)]
    public async Task Create_Duplicate_ThrowsInvalidOperationException()
    {
        _model.Perspectives.Add(new Microsoft.AnalysisServices.Tabular.Perspective { Name = "Finance" });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelPerspectiveCreate(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "Finance" }""")));
    }

    [Fact(Timeout = 5000)]
    public async Task Create_MissingName_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => new ModelPerspectiveCreate(_mockModelOps.Object)
                .HandleAsync(Parse("""{}""")));
    }

    // ─── Delete ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Delete_RemovesPerspective()
    {
        _model.Perspectives.Add(new Microsoft.AnalysisServices.Tabular.Perspective { Name = "ToDelete" });

        var result = await new ModelPerspectiveDelete(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "ToDelete" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.False(_model.Perspectives.Contains("ToDelete"));
    }

    [Fact(Timeout = 5000)]
    public async Task Delete_NotFound_ThrowsInvalidOperationException()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelPerspectiveDelete(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "Ghost" }""")));
    }

    // ─── Update ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Update_ChangesDescription()
    {
        _model.Perspectives.Add(new Microsoft.AnalysisServices.Tabular.Perspective { Name = "Finance", Description = "Old" });

        await new ModelPerspectiveUpdate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "Finance", "properties": { "description": "Updated desc" } }"""));

        Assert.Equal("Updated desc", _model.Perspectives["Finance"].Description);
    }

    [Fact(Timeout = 5000)]
    public async Task Update_Rename_ChangesName()
    {
        _model.Perspectives.Add(new Microsoft.AnalysisServices.Tabular.Perspective { Name = "OldName" });

        await new ModelPerspectiveUpdate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "OldName", "properties": { "name": "NewName" } }"""));

        Assert.False(_model.Perspectives.Contains("OldName"));
        Assert.True(_model.Perspectives.Contains("NewName"));
    }

    // ─── AddMembers ──────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task AddMembers_AddsTableToPerspective()
    {
        _model.Perspectives.Add(new Microsoft.AnalysisServices.Tabular.Perspective { Name = "SalesFocus" });

        var result = await new ModelPerspectiveAddMembers(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "perspective": "SalesFocus", "tables": ["Sales"] }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        var perspective = _model.Perspectives["SalesFocus"];
        Assert.True(perspective.PerspectiveTables.Contains("Sales"));
    }

    [Fact(Timeout = 5000)]
    public async Task AddMembers_PerspectiveNotFound_ThrowsInvalidOperationException()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelPerspectiveAddMembers(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "perspective": "Ghost", "tables": ["Sales"] }""")));
    }

    // ─── RemoveMembers ───────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task RemoveMembers_RemovesTableFromPerspective()
    {
        var perspective = new Microsoft.AnalysisServices.Tabular.Perspective { Name = "SalesFocus" };
        perspective.PerspectiveTables.Add(new PerspectiveTable { Table = _model.Tables["Sales"] });
        _model.Perspectives.Add(perspective);

        var result = await new ModelPerspectiveRemoveMembers(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "perspective": "SalesFocus", "tables": ["Sales"] }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.False(_model.Perspectives["SalesFocus"].PerspectiveTables.Contains("Sales"));
    }
}
