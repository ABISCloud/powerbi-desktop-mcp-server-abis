using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Relationship;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;

namespace PbiMcpServer.Tests.Capabilities.Write.Relationship;

public class ModelRelationshipExtendedTests
{
    private readonly Mock<IModelOperations> _mockModelOps;
    private readonly Model _model;
    private readonly TabularTable _factTable;
    private readonly TabularTable _dimTable;

    public ModelRelationshipExtendedTests()
    {
        _mockModelOps = new Mock<IModelOperations>();
        _model = new Model();

        _factTable = new TabularTable { Name = "fact_Sales" };
        _factTable.Columns.Add(new DataColumn { Name = "CustomerKey", DataType = DataType.Int64 });
        _dimTable = new TabularTable { Name = "dim_Customer" };
        _dimTable.Columns.Add(new DataColumn { Name = "CustomerKey", DataType = DataType.Int64 });

        _model.Tables.Add(_factTable);
        _model.Tables.Add(_dimTable);

        _mockModelOps.Setup(m => m.GetModel()).Returns(_model);
        _mockModelOps.Setup(m => m.RefreshModel());
        _mockModelOps.Setup(m => m.EnsureConnected());
        _mockModelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    // ─── ModelRelationshipFind ───────────────────────────────────────────────

    [Fact]
    public void RelationshipFind_Name_IsCorrect()
    {
        Assert.Equal("model.relationshipFind", new ModelRelationshipFind(_mockModelOps.Object).Name);
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipFind_ReturnsRelationshipsForTable()
    {
        var rel = new SingleColumnRelationship
        {
            Name = "rel_SalesCustomer",
            FromColumn = _factTable.Columns["CustomerKey"] as DataColumn,
            ToColumn = _dimTable.Columns["CustomerKey"] as DataColumn,
            IsActive = true
        };
        _model.Relationships.Add(rel);

        var result = await new ModelRelationshipFind(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "table": "fact_Sales" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(json.GetProperty("count").GetInt32() > 0);
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipFind_NoRelationships_ReturnsEmptyList()
    {
        var result = await new ModelRelationshipFind(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "table": "fact_Sales" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(0, json.GetProperty("count").GetInt32());
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipFind_UnknownTable_ReturnsEmptyList()
    {
        // RelationshipFind filters by table name in relationship endpoints — non-existent table returns empty
        var result = await new ModelRelationshipFind(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "table": "ghost_Table" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(0, json.GetProperty("count").GetInt32());
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipFind_MissingTableParam_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => new ModelRelationshipFind(_mockModelOps.Object)
                .HandleAsync(Parse("""{}""")));
    }

    // ─── ModelRelationshipActivate ───────────────────────────────────────────

    [Fact]
    public void RelationshipActivate_Name_IsCorrect()
    {
        Assert.Equal("model.relationshipActivate", new ModelRelationshipActivate(_mockModelOps.Object).Name);
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipActivate_SetsIsActiveTrue()
    {
        var rel = new SingleColumnRelationship
        {
            Name = "rel_SalesCustomer",
            FromColumn = _factTable.Columns["CustomerKey"] as DataColumn,
            ToColumn = _dimTable.Columns["CustomerKey"] as DataColumn,
            IsActive = false
        };
        _model.Relationships.Add(rel);

        var result = await new ModelRelationshipActivate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "rel_SalesCustomer" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(rel.IsActive, "Relationship should be active after activation");
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipActivate_NotFound_ThrowsInvalidOperationException()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelRelationshipActivate(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "ghost_rel" }""")));

        Assert.Contains("ghost_rel", ex.Message);
    }

    // ─── ModelRelationshipDeactivate ─────────────────────────────────────────

    [Fact]
    public void RelationshipDeactivate_Name_IsCorrect()
    {
        Assert.Equal("model.relationshipDeactivate", new ModelRelationshipDeactivate(_mockModelOps.Object).Name);
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipDeactivate_SetsIsActiveFalse()
    {
        var rel = new SingleColumnRelationship
        {
            Name = "rel_SalesCustomer",
            FromColumn = _factTable.Columns["CustomerKey"] as DataColumn,
            ToColumn = _dimTable.Columns["CustomerKey"] as DataColumn,
            IsActive = true
        };
        _model.Relationships.Add(rel);

        var result = await new ModelRelationshipDeactivate(_mockModelOps.Object)
            .HandleAsync(Parse("""{ "name": "rel_SalesCustomer" }"""));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.False(rel.IsActive, "Relationship should be inactive after deactivation");
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipDeactivate_NotFound_ThrowsInvalidOperationException()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new ModelRelationshipDeactivate(_mockModelOps.Object)
                .HandleAsync(Parse("""{ "name": "ghost_rel" }""")));

        Assert.Contains("ghost_rel", ex.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task RelationshipDeactivate_MissingParam_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => new ModelRelationshipDeactivate(_mockModelOps.Object)
                .HandleAsync(Parse("""{}""")));
    }
}
