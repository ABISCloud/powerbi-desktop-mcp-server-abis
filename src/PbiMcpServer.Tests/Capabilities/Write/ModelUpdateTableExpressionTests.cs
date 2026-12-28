using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.Table;
using PbiMcpServer.Infrastructure.Validation;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularPartition = Microsoft.AnalysisServices.Tabular.Partition;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;

namespace PbiMcpServer.Tests.Capabilities.Write;

/// <summary>
/// table_update_expression changes the DAX of a calculated table. It must reach the model through
/// exactly one IModelOperations.SaveChangesAsync call and leave no other trace: an earlier version
/// "validated" the expression by adding a temporary __ValidationTemp_ table to the live model and
/// saving it directly.
/// </summary>
public class ModelUpdateTableExpressionTests
{
    private const string OldExpression = "CALENDAR(DATE(2020,1,1), DATE(2020,12,31))";
    private const string NewExpression = "CALENDAR(DATE(2021,1,1), DATE(2021,12,31))";

    private readonly Mock<IModelOperations> _modelOps = new();
    private readonly Model _model = new();
    private readonly ModelUpdateTableExpression _capability;

    public ModelUpdateTableExpressionTests()
    {
        var calendar = new TabularTable { Name = "Calendar" };
        calendar.Partitions.Add(new TabularPartition
        {
            Name = "Calendar",
            Source = new CalculatedPartitionSource { Expression = OldExpression }
        });
        _model.Tables.Add(calendar);

        var sales = new TabularTable { Name = "Sales" };
        sales.Partitions.Add(new TabularPartition
        {
            Name = "Sales",
            Source = new MPartitionSource { Expression = "let Source = 1 in Source" }
        });
        _model.Tables.Add(sales);

        _modelOps.Setup(m => m.GetModel()).Returns(_model);
        _modelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);

        _capability = new ModelUpdateTableExpression(_modelOps.Object, new DaxExpressionValidator());
    }

    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    private string CalendarExpression() =>
        ((CalculatedPartitionSource)_model.Tables["Calendar"].Partitions["Calendar"].Source).Expression;

    [Fact(Timeout = 5000)]
    public async Task Update_ChangesTheExpression_WithOneSave_AndNoExtraTables()
    {
        var result = await _capability.HandleAsync(
            Parse($@"{{ ""table"": ""Calendar"", ""expression"": ""{NewExpression}"" }}"));
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;

        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(OldExpression, json.GetProperty("oldExpression").GetString());
        Assert.Equal(NewExpression, CalendarExpression());
        _modelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(new[] { "Calendar", "Sales" }, _model.Tables.Select(t => t.Name).OrderBy(n => n));
    }

    [Fact(Timeout = 5000)]
    public async Task Update_OnUnknownTable_Throws_AndSavesNothing()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _capability.HandleAsync(
            Parse($@"{{ ""table"": ""Missing"", ""expression"": ""{NewExpression}"" }}")));

        _modelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        Assert.Equal(OldExpression, CalendarExpression());
    }

    [Fact(Timeout = 5000)]
    public async Task Update_WhenTheEngineRejectsTheExpression_ReportsTheEngineError()
    {
        // The save is now the only place the engine sees the expression, so its error must reach
        // the caller as it is.
        _modelOps
            .Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("The syntax for ')' is incorrect."));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _capability.HandleAsync(
            Parse($@"{{ ""table"": ""Calendar"", ""expression"": ""{NewExpression}"" }}")));

        Assert.Equal("The syntax for ')' is incorrect.", ex.Message);
        _modelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(new[] { "Calendar", "Sales" }, _model.Tables.Select(t => t.Name).OrderBy(n => n));
    }

    [Fact(Timeout = 5000)]
    public async Task Update_WithUnbalancedBrackets_IsLeftToTheEngineToJudge()
    {
        // The built-in check only counts brackets and quotes and gives warnings. It does not block.
        const string unbalanced = "CALENDAR(DATE(2021,1,1), DATE(2021,12,31)";

        await _capability.HandleAsync(Parse($@"{{ ""table"": ""Calendar"", ""expression"": ""{unbalanced}"" }}"));

        Assert.Equal(unbalanced, CalendarExpression());
        _modelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        Assert.Equal(new[] { "Calendar", "Sales" }, _model.Tables.Select(t => t.Name).OrderBy(n => n));
    }

    [Fact(Timeout = 5000)]
    public async Task Update_OnPowerQueryTable_Throws_AndPointsToPbiWriteTable()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _capability.HandleAsync(
            Parse($@"{{ ""table"": ""Sales"", ""expression"": ""{NewExpression}"" }}")));

        Assert.Contains("pbi_write_table", ex.Message);
        _modelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}
