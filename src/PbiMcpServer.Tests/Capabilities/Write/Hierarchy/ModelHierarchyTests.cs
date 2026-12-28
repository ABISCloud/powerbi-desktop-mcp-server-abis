using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Hierarchy;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;

namespace PbiMcpServer.Tests.Capabilities.Write.Hierarchy;

public class ModelHierarchyTests
{
    private readonly Mock<IModelOperations> _mockModelOps;
    private readonly Model _model;
    private readonly TabularTable _table;

    public ModelHierarchyTests()
    {
        _mockModelOps = new Mock<IModelOperations>();
        _model = new Model();

        _table = new TabularTable { Name = "dim_Geography" };
        _table.Columns.Add(new DataColumn { Name = "Country", DataType = DataType.String });
        _table.Columns.Add(new DataColumn { Name = "Region", DataType = DataType.String });
        _table.Columns.Add(new DataColumn { Name = "City", DataType = DataType.String });
        _model.Tables.Add(_table);

        _mockModelOps.Setup(m => m.GetModel()).Returns(_model);
        _mockModelOps.Setup(m => m.RefreshModel());
        _mockModelOps.Setup(m => m.EnsureConnected());
        _mockModelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    // ─── Name properties ────────────────────────────────────────────────────

    [Fact] public void List_Name_IsCorrect() => Assert.Equal("model.hierarchyList", new ModelHierarchyList(_mockModelOps.Object).Name);
    [Fact] public void Create_Name_IsCorrect() => Assert.Equal("model.hierarchyCreate", new ModelHierarchyCreate(_mockModelOps.Object).Name);
    [Fact] public void Update_Name_IsCorrect() => Assert.Equal("model.hierarchyUpdate", new ModelHierarchyUpdate(_mockModelOps.Object).Name);
    [Fact] public void Delete_Name_IsCorrect() => Assert.Equal("model.hierarchyDelete", new ModelHierarchyDelete(_mockModelOps.Object).Name);
    [Fact] public void AddLevel_Name_IsCorrect() => Assert.Equal("model.hierarchyAddLevel", new ModelHierarchyAddLevel(_mockModelOps.Object).Name);
    [Fact] public void RemoveLevel_Name_IsCorrect() => Assert.Equal("model.hierarchyRemoveLevel", new ModelHierarchyRemoveLevel(_mockModelOps.Object).Name);
    [Fact] public void ReorderLevels_Name_IsCorrect() => Assert.Equal("model.hierarchyReorderLevels", new ModelHierarchyReorderLevels(_mockModelOps.Object).Name);

    // ─── List ────────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task List_NoHierarchies_ReturnsEmptyList()
    {
        var result = await new ModelHierarchyList(_mockModelOps.Object).HandleAsync(null);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(0, json.GetProperty("count").GetInt32());
    }

    [Fact(Timeout = 5000)]
    public async Task List_FilterByTable_ReturnsOnlyThatTablesHierarchies()
    {
        var h = new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "GeoHierarchy" };
        _table.Hierarchies.Add(h);

        var result = await new ModelHierarchyList(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "table": "dim_Geography" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.Equal(1, json.GetProperty("count").GetInt32());
    }

    // ─── Create ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Create_AddsHierarchyWithLevels()
    {
        var result = await new ModelHierarchyCreate(_mockModelOps.Object).HandleAsync(Parse("""
        {
          "table": "dim_Geography",
          "name": "GeoHierarchy",
          "levels": [
            { "name": "Country Level", "column": "Country", "ordinal": 0 },
            { "name": "Region Level", "column": "Region", "ordinal": 1 },
            { "name": "City Level", "column": "City", "ordinal": 2 }
          ]
        }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(_table.Hierarchies.Contains("GeoHierarchy"));
        Assert.Equal(3, _table.Hierarchies["GeoHierarchy"].Levels.Count);
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task Create_TableNotFound_ThrowsInvalidOperationException()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelHierarchyCreate(_mockModelOps.Object).HandleAsync(Parse("""
            { "table": "GhostTable", "name": "H1", "levels": [] }
            """)));

        Assert.Contains("GhostTable", ex.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task Create_DuplicateHierarchy_ThrowsInvalidOperationException()
    {
        _table.Hierarchies.Add(new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "Existing" });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelHierarchyCreate(_mockModelOps.Object).HandleAsync(Parse("""
            { "table": "dim_Geography", "name": "Existing", "levels": [] }
            """)));
    }

    [Fact(Timeout = 5000)]
    public async Task Create_MissingLevels_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => new ModelHierarchyCreate(_mockModelOps.Object).HandleAsync(Parse("""
            { "table": "dim_Geography", "name": "H1" }
            """)));
    }

    // ─── Update ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Update_ChangesDescription()
    {
        _table.Hierarchies.Add(new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "GeoH" });

        await new ModelHierarchyUpdate(_mockModelOps.Object).HandleAsync(Parse("""
        { "table": "dim_Geography", "name": "GeoH", "properties": { "description": "Geographic drill-down" } }
        """));

        Assert.Equal("Geographic drill-down", _table.Hierarchies["GeoH"].Description);
    }

    // ─── Delete ──────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Delete_RemovesHierarchy()
    {
        _table.Hierarchies.Add(new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "ToDelete" });

        var result = await new ModelHierarchyDelete(_mockModelOps.Object).HandleAsync(Parse("""
        { "table": "dim_Geography", "name": "ToDelete" }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.False(_table.Hierarchies.Contains("ToDelete"));
    }

    [Fact(Timeout = 5000)]
    public async Task Delete_NotFound_ThrowsInvalidOperationException()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelHierarchyDelete(_mockModelOps.Object).HandleAsync(Parse("""
            { "table": "dim_Geography", "name": "Ghost" }
            """)));
    }

    // ─── AddLevel ────────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task AddLevel_AddsLevelToExistingHierarchy()
    {
        _table.Hierarchies.Add(new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "GeoH" });

        var result = await new ModelHierarchyAddLevel(_mockModelOps.Object).HandleAsync(Parse("""
        { "table": "dim_Geography", "hierarchy": "GeoH", "name": "Country Level", "column": "Country" }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(1, _table.Hierarchies["GeoH"].Levels.Count);
    }

    [Fact(Timeout = 5000)]
    public async Task AddLevel_ColumnNotFound_ThrowsInvalidOperationException()
    {
        _table.Hierarchies.Add(new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "GeoH" });

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelHierarchyAddLevel(_mockModelOps.Object).HandleAsync(Parse("""
            { "table": "dim_Geography", "hierarchy": "GeoH", "name": "L1", "column": "GhostColumn" }
            """)));
    }

    // ─── RemoveLevel ─────────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task RemoveLevel_RemovesLevelFromHierarchy()
    {
        var hierarchy = new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "GeoH" };
        hierarchy.Levels.Add(new Level { Name = "Country Level", Column = _table.Columns["Country"], Ordinal = 0 });
        _table.Hierarchies.Add(hierarchy);

        var result = await new ModelHierarchyRemoveLevel(_mockModelOps.Object).HandleAsync(Parse("""
        { "table": "dim_Geography", "hierarchy": "GeoH", "levelName": "Country Level" }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(0, _table.Hierarchies["GeoH"].Levels.Count);
    }

    // ─── ReorderLevels ───────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task ReorderLevels_AssignsOrdinalsInOrder()
    {
        var hierarchy = new Microsoft.AnalysisServices.Tabular.Hierarchy { Name = "GeoH" };
        hierarchy.Levels.Add(new Level { Name = "City Level", Column = _table.Columns["City"], Ordinal = 0 });
        hierarchy.Levels.Add(new Level { Name = "Country Level", Column = _table.Columns["Country"], Ordinal = 1 });
        _table.Hierarchies.Add(hierarchy);

        await new ModelHierarchyReorderLevels(_mockModelOps.Object).HandleAsync(Parse("""
        {
          "table": "dim_Geography",
          "hierarchy": "GeoH",
          "levelNames": ["Country Level", "City Level"]
        }
        """));

        Assert.Equal(0, hierarchy.Levels["Country Level"].Ordinal);
        Assert.Equal(1, hierarchy.Levels["City Level"].Ordinal);
    }
}
