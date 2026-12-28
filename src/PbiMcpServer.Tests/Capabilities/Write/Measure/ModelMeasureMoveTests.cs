using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Measure;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;
using TabularMeasure = Microsoft.AnalysisServices.Tabular.Measure;

namespace PbiMcpServer.Tests.Capabilities.Write.Measure;

public class ModelMeasureMoveTests
{
    private readonly Mock<IModelOperations> _mockModelOps;
    private readonly Model _model;
    private readonly TabularTable _sourceTable;
    private readonly TabularTable _targetTable;

    public ModelMeasureMoveTests()
    {
        _mockModelOps = new Mock<IModelOperations>();
        _model = new Model();

        _sourceTable = new TabularTable { Name = "SourceTable" };
        _targetTable = new TabularTable { Name = "TargetTable" };
        _model.Tables.Add(_sourceTable);
        _model.Tables.Add(_targetTable);

        _mockModelOps.Setup(m => m.GetModel()).Returns(_model);
        _mockModelOps.Setup(m => m.RefreshModel());
        _mockModelOps.Setup(m => m.EnsureConnected());
        _mockModelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private ModelMeasureMove BuildCapability() => new ModelMeasureMove(_mockModelOps.Object);

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void Name_IsCorrect()
    {
        Assert.Equal("model.measureMove", BuildCapability().Name);
    }

    [Fact(Timeout = 5000)]
    public async Task Move_ExistingMeasure_ToNewTable_Succeeds()
    {
        _sourceTable.Measures.Add(new TabularMeasure
        {
            Name = "Total Sales",
            Expression = "SUM([Amount])",
            Description = "Total revenue",
            FormatString = "#,##0"
        });

        var result = await BuildCapability().HandleAsync(Parse("""
        { "name": "Total Sales", "fromTable": "SourceTable", "toTable": "TargetTable" }
        """));

        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.False(_sourceTable.Measures.Contains("Total Sales"), "Measure should be removed from source table");
        Assert.True(_targetTable.Measures.Contains("Total Sales"), "Measure should exist in target table");
    }

    [Fact(Timeout = 5000)]
    public async Task Move_PreservesExpression()
    {
        const string expr = "DIVIDE(SUM([Sales]), SUM([Cost]), 0)";
        _sourceTable.Measures.Add(new TabularMeasure { Name = "Margin", Expression = expr });

        await BuildCapability().HandleAsync(Parse("""
        { "name": "Margin", "fromTable": "SourceTable", "toTable": "TargetTable" }
        """));

        Assert.Equal(expr, _targetTable.Measures["Margin"].Expression);
    }

    [Fact(Timeout = 5000)]
    public async Task Move_PreservesDescription()
    {
        _sourceTable.Measures.Add(new TabularMeasure
        {
            Name = "KPI",
            Expression = "1",
            Description = "Important business metric"
        });

        await BuildCapability().HandleAsync(Parse("""
        { "name": "KPI", "fromTable": "SourceTable", "toTable": "TargetTable" }
        """));

        Assert.Equal("Important business metric", _targetTable.Measures["KPI"].Description);
    }

    [Fact(Timeout = 5000)]
    public async Task Move_CallsSaveChanges_Once()
    {
        _sourceTable.Measures.Add(new TabularMeasure { Name = "M1", Expression = "1" });

        await BuildCapability().HandleAsync(Parse("""
        { "name": "M1", "fromTable": "SourceTable", "toTable": "TargetTable" }
        """));

        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact(Timeout = 5000)]
    public async Task Move_MeasureNotFound_ThrowsInvalidOperationException()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => BuildCapability().HandleAsync(Parse("""
            { "name": "NonExistent", "fromTable": "SourceTable", "toTable": "TargetTable" }
            """)));

        Assert.Contains("NonExistent", ex.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task Move_SourceTableNotFound_ThrowsInvalidOperationException()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => BuildCapability().HandleAsync(Parse("""
            { "name": "M1", "fromTable": "GhostTable", "toTable": "TargetTable" }
            """)));

        Assert.Contains("GhostTable", ex.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task Move_TargetTableNotFound_ThrowsInvalidOperationException()
    {
        _sourceTable.Measures.Add(new TabularMeasure { Name = "M1", Expression = "1" });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => BuildCapability().HandleAsync(Parse("""
            { "name": "M1", "fromTable": "SourceTable", "toTable": "GhostTarget" }
            """)));

        Assert.Contains("GhostTarget", ex.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task MissingName_ThrowsException()
    {
        // GetProperty throws KeyNotFoundException when key is absent
        await Assert.ThrowsAnyAsync<Exception>(
            () => BuildCapability().HandleAsync(Parse("""
            { "fromTable": "SourceTable", "toTable": "TargetTable" }
            """)));
    }

    [Fact(Timeout = 5000)]
    public async Task NullParameters_ThrowsArgumentException()
    {
        await Assert.ThrowsAsync<ArgumentException>(
            () => BuildCapability().HandleAsync(null));
    }
}
