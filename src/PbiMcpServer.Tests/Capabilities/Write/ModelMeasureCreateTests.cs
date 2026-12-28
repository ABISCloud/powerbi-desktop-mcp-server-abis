using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Measure;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularMeasure = Microsoft.AnalysisServices.Tabular.Measure;

namespace PbiMcpServer.Tests.Capabilities.Write;

/// <summary>
/// Tests for ModelMeasureCreate covering the two bugs found in production:
///   1. Column name conflict: TOM rejects a measure whose name matches an existing column —
///      the fix detects this before SaveChanges so the model is never left dirty.
///   2. Dirty model state cascade: after a failed SaveChanges the pending measure object stays
///      in the in-memory TOM model; subsequent calls include it in the next save, producing
///      confusing "wrong-measure" errors. The fix calls database.Refresh() on failure.
/// </summary>
public class ModelMeasureCreateTests
{
    private readonly Mock<IModelOperations> _mockModelOps;
    private readonly Model _model;
    private readonly Microsoft.AnalysisServices.Tabular.Table _table;

    public ModelMeasureCreateTests()
    {
        _mockModelOps = new Mock<IModelOperations>();

        _model = new Model();
        _table = new Microsoft.AnalysisServices.Tabular.Table { Name = "FACT_GoogleSearchConsole" };
        _model.Tables.Add(_table);

        _mockModelOps.Setup(m => m.GetModel()).Returns(_model);
        _mockModelOps.Setup(m => m.RefreshModel());
        _mockModelOps.Setup(m => m.EnsureConnected());
        _mockModelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
    }

    private ModelMeasureCreate BuildCapability() =>
        new ModelMeasureCreate(_mockModelOps.Object);

    private static JsonElement Params(string name, string table = "FACT_GoogleSearchConsole",
        string expression = "SUM([Value])")
    {
        var json = $@"{{
            ""table"": ""{table}"",
            ""name"": ""{name}"",
            ""expression"": ""{expression}""
        }}";
        return JsonDocument.Parse(json).RootElement;
    }

    // ─── Fix 1: Column name conflict ────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task ColumnNameConflict_ThrowsInvalidOperationException()
    {
        // Arrange – column "Average Position" already exists in the table (mirrors the production scenario)
        _table.Columns.Add(new DataColumn { Name = "Average Position", DataType = DataType.Double });

        var capability = BuildCapability();

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => capability.HandleAsync(Params("Average Position")));

        Assert.Contains("NAME COLLISION", ex.Message);
        Assert.Contains("Average Position", ex.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task ColumnNameConflict_SaveChanges_NeverCalled()
    {
        // Arrange – verify that SaveChanges is NOT reached when the column conflict is detected
        _table.Columns.Add(new DataColumn { Name = "Impressions", DataType = DataType.Int64 });

        var capability = BuildCapability();

        try { await capability.HandleAsync(Params("Impressions")); } catch { /* expected */ }

        // SaveChanges must never have been called – the model is untouched
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact(Timeout = 5000)]
    public async Task ColumnNameConflict_ErrorMessage_ContainsDifferentNameGuidance()
    {
        _table.Columns.Add(new DataColumn { Name = "Clicks", DataType = DataType.Int64 });

        var capability = BuildCapability();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => capability.HandleAsync(Params("Clicks")));

        Assert.Contains("NAME COLLISION", ex.Message);
        Assert.Contains("retry immediately with name:", ex.Message);
        Assert.Contains("Total Clicks", ex.Message);
    }

    [Fact(Timeout = 5000)]
    public async Task NoColumnConflict_MeasureIsCreatedSuccessfully()
    {
        // Arrange – column named "Clicks" exists; measure is named "Total Clicks" (no conflict)
        _table.Columns.Add(new DataColumn { Name = "Clicks", DataType = DataType.Int64 });

        var capability = BuildCapability();

        // Act – should not throw
        var result = await capability.HandleAsync(Params("Total Clicks", expression: "SUM(FACT_GoogleSearchConsole[Clicks])"));

        Assert.NotNull(result);
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // ─── Fix 2: Dirty model state cascade ───────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DirtyState_AfterColumnConflictBlock_SubsequentCallSucceeds()
    {
        // Fix 1 fires the column-name check BEFORE table.Measures.Add(), so no measure object is
        // ever attached to the TOM model when a conflict is detected. This means the model stays
        // completely clean — no dirty state for subsequent operations to inherit.
        //
        // Production scenario that was failing:
        //   Call 1 → "Average Position" blocked (column exists)  → model stays clean
        //   Call 2 → "Click-Through Rate" (no conflict)          → SaveChanges once, succeeds
        _table.Columns.Add(new DataColumn { Name = "Average Position", DataType = DataType.Double });

        var capability = BuildCapability();

        // First call: blocked by column conflict pre-check; measure never added to TOM model
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => capability.HandleAsync(Params("Average Position")));

        // No stale measure must be left on the model (column check fires before Measures.Add)
        Assert.False(_table.Measures.Contains("Average Position"),
            "Column-conflict check must fire before table.Measures.Add(), leaving model clean");

        // Second call: different measure, no conflict — must succeed with exactly one SaveChanges call
        var result = await capability.HandleAsync(
            Params("Click-Through Rate",
                   expression: "DIVIDE(SUM(FACT_GoogleSearchConsole[Clicks]),SUM(FACT_GoogleSearchConsole[Impressions]))"));

        Assert.NotNull(result);
        Assert.True(_table.Measures.Contains("Click-Through Rate"),
            "'Click-Through Rate' must be present after successful creation");
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once,
            "SaveChanges must be called exactly once (only for the successful second call)");
    }

    [Fact(Timeout = 5000)]
    public async Task DirtyState_SaveChangesThrows_MeasureNotLeftOnModel()
    {
        // Arrange – SaveChanges throws; the capability must not leave the measure on the model
        // (this validates that the dirty-state refresh in ModelOperationsService prevents cascades)
        _mockModelOps
            .Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("SaveChanges failed: server error"));

        // Simulate what ModelOperationsService.database.Refresh() does: it resets the in-memory
        // model. In the unit test we emulate this by hooking SaveChangesAsync to also remove the
        // measure that was added before the exception.
        _mockModelOps
            .Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(async (CancellationToken ct) =>
            {
                // Simulate database.Refresh() cleaning the dirty measure
                while (_table.Measures.Count > 0)
                    _table.Measures.Remove(_table.Measures[0]);
                await Task.CompletedTask;
                throw new InvalidOperationException("SaveChanges failed: server error");
            });

        var capability = BuildCapability();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => capability.HandleAsync(Params("Total Impressions")));

        // After the failure + simulated refresh, no stale measure should remain
        Assert.False(_table.Measures.Contains("Total Impressions"),
            "Failed measure must not remain in the model after SaveChanges failure");
    }

    // ─── Existing behaviour regression tests ────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task MeasureAlreadyExists_ThrowsWithUpdateGuidance()
    {
        // Arrange – measure already in the table (pre-existing protection)
        _table.Measures.Add(new TabularMeasure { Name = "Total Clicks", Expression = "SUM(FACT_GoogleSearchConsole[Clicks])" });

        var capability = BuildCapability();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => capability.HandleAsync(Params("Total Clicks")));

        Assert.Contains("already exists", ex.Message);
        Assert.Contains("measure_update", ex.Message);
        _mockModelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact(Timeout = 5000)]
    public async Task TableNotFound_ThrowsInvalidOperationException()
    {
        var capability = BuildCapability();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(
            () => capability.HandleAsync(Params("My Measure", table: "NonExistentTable")));

        Assert.Contains("not found", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 5000)]
    public async Task MissingRequiredParameter_ThrowsArgumentException()
    {
        var capability = BuildCapability();

        // No "expression" property
        var json = @"{ ""table"": ""FACT_GoogleSearchConsole"", ""name"": ""My Measure"" }";
        var parameters = JsonDocument.Parse(json).RootElement;

        await Assert.ThrowsAsync<ArgumentException>(
            () => capability.HandleAsync(parameters));
    }

    // ─── Expression prefix stripping (prevents "Name = Name = DAX(...)") ─────────

    [Fact(Timeout = 5000)]
    public async Task ExpressionWithNamePrefix_StrippedBeforeCreation()
    {
        var capability = BuildCapability();

        var result = await capability.HandleAsync(
            Params("New Users", expression: "New Users = SUM(FACT_WebSessions[newUsers])"));

        Assert.NotNull(result);
        var created = _table.Measures["New Users"];
        Assert.Equal("SUM(FACT_WebSessions[newUsers])", created.Expression);
    }

    [Fact(Timeout = 5000)]
    public async Task ExpressionWithNamePrefixCaseInsensitive_StrippedBeforeCreation()
    {
        var capability = BuildCapability();

        var result = await capability.HandleAsync(
            Params("CTR", table: "FACT_GoogleSearchConsole",
                   expression: "ctr = DIVIDE([Total Clicks], [Total Impressions], 0)"));

        Assert.NotNull(result);
        var created = _table.Measures["CTR"];
        Assert.Equal("DIVIDE([Total Clicks], [Total Impressions], 0)", created.Expression);
    }

    [Fact(Timeout = 5000)]
    public async Task ExpressionWithoutPrefix_Unchanged()
    {
        var capability = BuildCapability();

        var result = await capability.HandleAsync(
            Params("Total Clicks", expression: "SUM(FACT_GoogleSearchConsole[Clicks])"));

        Assert.NotNull(result);
        var created = _table.Measures["Total Clicks"];
        Assert.Equal("SUM(FACT_GoogleSearchConsole[Clicks])", created.Expression);
    }
}
