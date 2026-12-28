using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.V2;
using PbiMcpServer.Infrastructure.Validation;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Phase4;

public class SidecarConsolidationRegressionTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public async Task Class1_JoinKindLeft_BlockedBeforeTomSubmit()
    {
        var model = new Model();
        var ops = MockOps(model);
        var capability = new PbiWriteTable(ops.Object, new ModelStateCache(ops.Object), new AbisWriteRulesValidator());
        var result = await capability.HandleAsync(Parse(@"{ ""name"": ""FACT_X"", ""action"": ""upsert"", ""mExpression"": ""let j = Table.NestedJoin(a,{\""k\""},b,{\""k\""},\""x\"",JoinKind.Left) in j"" }"));
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Contains(json.GetProperty("validationErrors").EnumerateArray(), e => e.GetProperty("Rule").GetString() == "MV-1");
    }

    [Fact]
    public async Task Class2_CrossModelFactRef_Blocked()
    {
        var model = new Model();
        var ops = MockOps(model);
        var capability = new PbiWriteTable(ops.Object, new ModelStateCache(ops.Object), new AbisWriteRulesValidator());
        var result = await capability.HandleAsync(Parse(@"{ ""name"": ""FACT_X"", ""action"": ""upsert"", ""mExpression"": ""let s = DIM_Date in s"" }"));
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.Contains(json.GetProperty("validationErrors").EnumerateArray(), e => e.GetProperty("Rule").GetString() == "MV-3");
    }

    [Fact]
    public async Task Class4_SchemaNotMaterialized_ReturnsNextStep()
    {
        var model = new Model();
        var table = new Table { Name = "FACT_X" };
        table.Columns.Add(new DataColumn { Name = "RowNumber-1", DataType = DataType.Int64 });
        table.Partitions.Add(new Partition { Name = "FACT_X", Source = new MPartitionSource { Expression = "let x = #table({}, {}) in x" } });
        model.Tables.Add(table);

        var ops = MockOps(model);
        var capability = new PbiWriteTable(ops.Object, new ModelStateCache(ops.Object), new AbisWriteRulesValidator());
        var result = await capability.HandleAsync(Parse(@"{ ""name"": ""FACT_X"", ""action"": ""upsert"", ""mExpression"": ""let x = #table({}, {}) in x"" }"));
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.Equal("SchemaNotMaterialized", json.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task Class7_MeasureUpsert_ReplayIsSkipped()
    {
        var model = BuildFactModel();
        var ops = MockOps(model);
        var capability = new PbiWriteMeasure(ops.Object, new DaxExpressionValidator(), new ModelStateCache(ops.Object));
        var payload = Parse(@"{ ""measures"": { ""table"": ""FACT_X"", ""name"": ""M1"", ""expression"": ""SUM('FACT_X'[Amount])"" } }");
        await capability.HandleAsync(payload);
        var second = await capability.HandleAsync(payload);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(second)).RootElement;
        Assert.Equal(1, json.GetProperty("skipped").GetInt32());
    }

    [Fact]
    public async Task Class10_TableSelectColumnsOnFact_Blocked()
    {
        var model = new Model();
        var ops = MockOps(model);
        var capability = new PbiWriteTable(ops.Object, new ModelStateCache(ops.Object), new AbisWriteRulesValidator());
        var result = await capability.HandleAsync(Parse(@"{ ""name"": ""FACT_X"", ""action"": ""upsert"", ""mExpression"": ""let Source = raw_sales, x = Table.SelectColumns(Source,{\""A\""}) in x"" }"));
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.Contains(json.GetProperty("validationErrors").EnumerateArray(), e => e.GetProperty("Rule").GetString() == "MV-4");
    }

    [Fact]
    public async Task Class11_KeyNaming_Blocked()
    {
        var model = new Model();
        var ops = MockOps(model);
        var capability = new PbiWriteTable(ops.Object, new ModelStateCache(ops.Object), new AbisWriteRulesValidator());
        var result = await capability.HandleAsync(Parse(@"{ ""name"": ""DIM_X"", ""action"": ""upsert"", ""mExpression"": ""let x = [CustomerKey = 1] in x"" }"));
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.Contains(json.GetProperty("validationErrors").EnumerateArray(), e => e.GetProperty("Rule").GetString() == "MV-5");
    }

    [Fact]
    public async Task Class8_ConsolidatedTools_Reachable()
    {
        var model = BuildFactModel();
        var ops = MockOps(model);
        var connect = new PbiConnect(new Mock<TomConnectionManager>().Object, new PortDiscoveryService(null, "C:\\does-not-exist"), ops.Object);
        var read = new PbiRead(ops.Object, new DmvQueryService(new Mock<TomConnectionManager>().Object), new TomMetadataProvider(new Mock<TomConnectionManager>().Object), new ModelStateCache(ops.Object));
        var table = new PbiWriteTable(ops.Object, new ModelStateCache(ops.Object), new AbisWriteRulesValidator());
        var measure = new PbiWriteMeasure(ops.Object, new DaxExpressionValidator(), new ModelStateCache(ops.Object));
        var relationship = new PbiWriteRelationship(ops.Object, new ModelStateCache(ops.Object));

        Assert.Equal("pbi.connect", connect.Name);
        Assert.Equal("pbi.read", read.Name);
        Assert.Equal("pbi.writeTable", table.Name);
        Assert.Equal("pbi.writeMeasure", measure.Name);
        Assert.Equal("pbi.writeRelationship", relationship.Name);
    }

    private static Mock<IModelOperations> MockOps(Model model)
    {
        var ops = new Mock<IModelOperations>();
        ops.Setup(o => o.GetModel()).Returns(model);
        ops.Setup(o => o.EnsureConnected());
        ops.Setup(o => o.RefreshModel());
        ops.Setup(o => o.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return ops;
    }

    private static Model BuildFactModel()
    {
        var model = new Model();
        var table = new Table { Name = "FACT_X" };
        table.Columns.Add(new DataColumn { Name = "Amount", DataType = DataType.Double });
        table.Columns.Add(new DataColumn { Name = "DateKey", DataType = DataType.Int64 });
        model.Tables.Add(table);
        return model;
    }
}
