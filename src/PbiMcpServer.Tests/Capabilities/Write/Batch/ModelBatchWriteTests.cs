using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Batch;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;
using TabularMeasure = Microsoft.AnalysisServices.Tabular.Measure;

namespace PbiMcpServer.Tests.Capabilities.Write.Batch;

public class ModelBatchWriteTests
{
    private readonly Mock<IModelOperations> _mockModelOps;
    private readonly Model _model;

    public ModelBatchWriteTests()
    {
        _mockModelOps = new Mock<IModelOperations>();
        _model = new Model();

        _mockModelOps.Setup(m => m.GetModel()).Returns(_model);
        _mockModelOps.Setup(m => m.RefreshModel());
        _mockModelOps.Setup(m => m.EnsureConnected());
        _mockModelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private ModelBatchWrite BuildCapability() => new ModelBatchWrite(_mockModelOps.Object);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Name_IsCorrect()
    {
        Assert.Equal("model.batchWrite", BuildCapability().Name);
    }

    [Fact(Timeout = 5000)]
    public async Task CreateMeasure_InBatch_AddsToModel()
    {
        var table = new TabularTable { Name = "Sales" };
        _model.Tables.Add(table);

        var result = await BuildCapability().HandleAsync(Parse("""
        {
          "operations": [
            { "type": "measure", "action": "create", "params": { "table": "Sales", "name": "Total Sales", "expression": "SUM([Amount])" } }
          ]
        }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(table.Measures.Contains("Total Sales"));
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task CreateMultipleMeasures_SingleSaveChanges()
    {
        var table = new TabularTable { Name = "Sales" };
        _model.Tables.Add(table);

        await BuildCapability().HandleAsync(Parse("""
        {
          "operations": [
            { "type": "measure", "action": "create", "params": { "table": "Sales", "name": "M1", "expression": "SUM([A])" } },
            { "type": "measure", "action": "create", "params": { "table": "Sales", "name": "M2", "expression": "SUM([B])" } },
            { "type": "measure", "action": "create", "params": { "table": "Sales", "name": "M3", "expression": "SUM([C])" } }
          ]
        }
        """));

        Assert.True(table.Measures.Contains("M1"));
        Assert.True(table.Measures.Contains("M2"));
        Assert.True(table.Measures.Contains("M3"));
        // Batch means exactly 1 SaveChanges regardless of operation count
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task CreateTable_InBatch_AddsTableToModel()
    {
        var result = await BuildCapability().HandleAsync(Parse("""
        {
          "operations": [
            { "type": "table", "action": "create", "params": { "name": "NewTable" } }
          ]
        }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.True(_model.Tables.Contains("NewTable"));
    }

    [Fact(Timeout = 5000)]
    public async Task DeleteMeasure_InBatch_RemovesFromModel()
    {
        var table = new TabularTable { Name = "Sales" };
        table.Measures.Add(new TabularMeasure { Name = "Old Measure", Expression = "1" });
        _model.Tables.Add(table);

        await BuildCapability().HandleAsync(Parse("""
        {
          "operations": [
            { "type": "measure", "action": "delete", "params": { "table": "Sales", "name": "Old Measure" } }
          ]
        }
        """));

        Assert.False(table.Measures.Contains("Old Measure"));
    }

    [Fact(Timeout = 5000)]
    public async Task RenameMeasure_InBatch_UpdatesName()
    {
        var table = new TabularTable { Name = "Sales" };
        table.Measures.Add(new TabularMeasure { Name = "OldName", Expression = "1" });
        _model.Tables.Add(table);

        await BuildCapability().HandleAsync(Parse("""
        {
          "operations": [
            { "type": "measure", "action": "rename", "params": { "table": "Sales", "name": "OldName", "newName": "NewName" } }
          ]
        }
        """));

        Assert.False(table.Measures.Contains("OldName"));
        Assert.True(table.Measures.Contains("NewName"));
    }

    [Fact(Timeout = 5000)]
    public async Task CreateAndDeleteInOneBatch_BothApplied()
    {
        var table = new TabularTable { Name = "Sales" };
        table.Measures.Add(new TabularMeasure { Name = "ToDelete", Expression = "1" });
        _model.Tables.Add(table);

        await BuildCapability().HandleAsync(Parse("""
        {
          "operations": [
            { "type": "measure", "action": "create", "params": { "table": "Sales", "name": "NewM", "expression": "SUM([X])" } },
            { "type": "measure", "action": "delete", "params": { "table": "Sales", "name": "ToDelete" } }
          ]
        }
        """));

        Assert.True(table.Measures.Contains("NewM"));
        Assert.False(table.Measures.Contains("ToDelete"));
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task InvalidOperationType_ContinueOnError_ReturnsPartialSuccess()
    {
        var table = new TabularTable { Name = "Sales" };
        _model.Tables.Add(table);

        var result = await BuildCapability().HandleAsync(Parse("""
        {
          "operations": [
            { "type": "measure", "action": "create", "params": { "table": "Sales", "name": "Good", "expression": "1" } },
            { "type": "unknown", "action": "create", "params": {} }
          ],
          "options": { "continueOnError": true }
        }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        // Good measure should have been added
        Assert.True(table.Measures.Contains("Good"));
    }

    [Fact(Timeout = 5000)]
    public async Task EmptyOperations_ReturnsSuccess()
    {
        var result = await BuildCapability().HandleAsync(Parse("""
        { "operations": [] }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
    }

    [Fact(Timeout = 5000)]
    public async Task NullParameters_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => BuildCapability().HandleAsync(null));
    }
}
