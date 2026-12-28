using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Services.Reporting.Write;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

public class FieldReferenceResolverTests
{
    private static FieldReferenceResolver BuildResolver()
    {
        var model = new Model();
        var sales = new Table { Name = "Sales" };
        sales.Columns.Add(new DataColumn { Name = "Amount", DataType = DataType.Double });
        sales.Measures.Add(new Measure { Name = "TotalSalesAmount", Expression = "SUM(Sales[Amount])" });
        model.Tables.Add(sales);

        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.EnsureConnected());
        modelOps.Setup(m => m.RefreshModel());
        modelOps.Setup(m => m.GetModel()).Returns(model);

        var cache = new ModelStateCache(modelOps.Object);
        return new FieldReferenceResolver(cache);
    }

    [Fact]
    public void Resolve_MeasureByName_ReturnsMeasureKind()
    {
        var result = BuildResolver().Resolve("Sales", "TotalSalesAmount", kindHint: null);

        Assert.True(result.Success);
        Assert.Equal(FieldKind.Measure, result.Resolved!.Kind);
    }

    [Fact]
    public void Resolve_ColumnByName_ReturnsColumnKind()
    {
        var result = BuildResolver().Resolve("Sales", "Amount", kindHint: null);

        Assert.True(result.Success);
        Assert.Equal(FieldKind.Column, result.Resolved!.Kind);
    }

    [Fact]
    public void Resolve_ColumnHintButFieldIsMeasure_Fails()
    {
        var result = BuildResolver().Resolve("Sales", "TotalSalesAmount", kindHint: "column");

        Assert.False(result.Success);
        Assert.Contains("not found", result.Error);
    }

    [Fact]
    public void Resolve_UnknownTable_Fails()
    {
        var result = BuildResolver().Resolve("NoSuchTable", "Amount", kindHint: null);

        Assert.False(result.Success);
        Assert.Contains("Table", result.Error);
    }

    [Fact]
    public void Resolve_UnknownField_Fails()
    {
        var result = BuildResolver().Resolve("Sales", "NoSuchField", kindHint: null);

        Assert.False(result.Success);
        Assert.Contains("not found", result.Error);
    }
}
