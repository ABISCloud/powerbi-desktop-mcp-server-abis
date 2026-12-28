using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Infrastructure.Robustness;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Phase3;

/// <summary>
/// Regression tests for the namedexpression_* target validation.
/// Calling namedexpression_update/get/delete with a table name (whose M code lives on the
/// table's partition, not in model.Expressions) previously failed with an unhelpful generic
/// error after entering the write path. The service must now reject bad targets up front
/// with an error that redirects to the correct tool.
/// </summary>
public class NamedExpressionTargetValidationTests
{
    private static Model CreateModel()
    {
        var model = new Model();

        model.Expressions.Add(new NamedExpression
        {
            Name = "SharedQuery",
            Kind = ExpressionKind.M,
            Expression = "let Source = #table({\"ID\"}, {{1}}) in Source"
        });

        // Power Query-sourced table (M partition)
        var mTable = new Table { Name = "FACT_Spenden_Woche" };
        mTable.Partitions.Add(new Microsoft.AnalysisServices.Tabular.Partition
        {
            Name = "FACT_Spenden_Woche",
            Source = new MPartitionSource { Expression = "let Source = SharedQuery in Source" }
        });
        model.Tables.Add(mTable);

        // Calculated table (DAX partition)
        var calcTable = new Table { Name = "dim_Datum" };
        calcTable.Partitions.Add(new Microsoft.AnalysisServices.Tabular.Partition
        {
            Name = "dim_Datum",
            Source = new CalculatedPartitionSource { Expression = "CALENDARAUTO()" }
        });
        model.Tables.Add(calcTable);

        return model;
    }

    private static NamedExpressionService CreateService(Model model)
    {
        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.EnsureConnected());
        modelOps.Setup(m => m.GetModel()).Returns(model);

        var connectionManager = new Mock<TomConnectionManager>(MockBehavior.Loose);
        var sessionGuard = new DesktopSessionGuard(connectionManager.Object);
        var writerGate = new SingleWriterGate();
        var savePolicy = new SaveChangesPolicy();

        return new NamedExpressionService(modelOps.Object, sessionGuard, writerGate, savePolicy);
    }

    [Fact(Timeout = 10000)]
    public async Task Update_WithPowerQueryTableName_ShouldRedirectToPbiWriteTable()
    {
        var service = CreateService(CreateModel());

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.UpdateNamedExpressionAsync("FACT_Spenden_Woche", "let Source = 1 in Source"));

        Assert.Contains("is a table, not a Shared Expression", ex.Message);
        Assert.Contains("pbi_write_table", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public async Task Update_WithCalculatedTableName_ShouldRedirectToTableUpdateExpression()
    {
        var service = CreateService(CreateModel());

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.UpdateNamedExpressionAsync("dim_Datum", "let Source = 1 in Source"));

        Assert.Contains("is a table, not a Shared Expression", ex.Message);
        Assert.Contains("table_update_expression", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public async Task Update_WithUnknownName_ShouldListAvailableSharedExpressions()
    {
        var service = CreateService(CreateModel());

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.UpdateNamedExpressionAsync("DoesNotExist", "let Source = 1 in Source"));

        Assert.Contains("not found", ex.Message);
        Assert.Contains("SharedQuery", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public async Task Get_WithTableName_ShouldRedirectToPbiWriteTable()
    {
        var service = CreateService(CreateModel());

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetNamedExpressionAsync("FACT_Spenden_Woche"));

        Assert.Contains("is a table, not a Shared Expression", ex.Message);
        Assert.Contains("pbi_write_table", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public async Task Delete_WithTableName_ShouldRedirectInsteadOfEnteringWritePath()
    {
        var service = CreateService(CreateModel());

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.DeleteNamedExpressionAsync("dim_Datum", confirm: true));

        Assert.Contains("is a table, not a Shared Expression", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public async Task Create_WithExistingTableName_ShouldExplainNameCollision()
    {
        var service = CreateService(CreateModel());

        var ex = await Assert.ThrowsAsync<ArgumentException>(() =>
            service.CreateNamedExpressionAsync("FACT_Spenden_Woche", "let Source = 1 in Source"));

        Assert.Contains("a table with that name already exists", ex.Message);
        Assert.Contains("pbi_write_table", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public async Task Get_WithValidSharedExpression_ShouldStillSucceed()
    {
        var service = CreateService(CreateModel());

        var info = await service.GetNamedExpressionAsync("SharedQuery");

        Assert.Equal("SharedQuery", info.Name);
        Assert.Equal("M", info.Kind);
        Assert.NotEmpty(info.Expression);
    }
}
