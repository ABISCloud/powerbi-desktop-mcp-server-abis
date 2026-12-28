using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.V2;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Validation;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.V2;

public class V2CapabilitiesTests
{
    private static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public async Task PbiConnect_ReturnsPreflightSnapshot()
    {
        var model = new Model();
        model.Culture = "en-US";
        var database = new Database { Name = "Model", CompatibilityLevel = 1601 };
        database.Model = model;

        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.EnsureConnected());
        modelOps.Setup(m => m.GetModel()).Returns(model);

        var conn = new Mock<TomConnectionManager>();
        conn.SetupProperty(c => c.ConnectionString);
        conn.Setup(c => c.TestConnection()).Returns(true);

        var discovery = new Mock<PortDiscoveryService>(null, "C:\\does-not-exist");
        discovery.Setup(d => d.GetAllPortInfo()).Returns(new List<PortInfo>
        {
            new() { Server = "localhost:12345", WorkspacePath = "C:\\workspace", Databases = new List<string> { "Model" } }
        });

        var capability = new PbiConnect(conn.Object, discovery.Object, modelOps.Object);
        var result = await capability.HandleAsync(Parse(@"{ ""port"": ""12345"" }"));
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;

        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal("12345", json.GetProperty("port").GetString());
        Assert.Equal("all_materialized", json.GetProperty("schemaState").GetString());
    }

    [Fact]
    public async Task PbiRead_TablesScope_ReturnsTableRows()
    {
        var model = BuildSimpleModel();
        var modelOps = MockModelOps(model);
        var cache = new ModelStateCache(modelOps.Object);
        var dmv = new DmvQueryService(new Mock<TomConnectionManager>().Object);
        var metadata = new TomMetadataProvider(new Mock<TomConnectionManager>().Object);
        var capability = new PbiRead(modelOps.Object, dmv, metadata, cache);

        var result = await capability.HandleAsync(Parse(@"{ ""scope"": ""tables"" }"));
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;

        Assert.Equal("tables", json.GetProperty("scope").GetString());
        Assert.True(json.GetProperty("data").EnumerateArray().Any());
    }

    [Fact]
    public async Task PbiWriteTable_Upsert_CreateThenNoChange()
    {
        var model = new Model();
        var modelOps = MockModelOps(model);
        var cache = new ModelStateCache(modelOps.Object);
        var capability = new PbiWriteTable(modelOps.Object, cache, new AbisWriteRulesValidator());

        var create = await capability.HandleAsync(Parse(@"{ ""name"": ""FACT_Sales"", ""action"": ""upsert"", ""process"": false, ""mExpression"": ""let Source = #table({}, {}) in Source"" }"));
        var createJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(create)).RootElement;
        Assert.True(createJson.GetProperty("success").GetBoolean());
        Assert.Equal("created", createJson.GetProperty("action").GetString());

        var second = await capability.HandleAsync(Parse(@"{ ""name"": ""FACT_Sales"", ""action"": ""upsert"", ""process"": false, ""mExpression"": ""let Source = #table({}, {}) in Source"" }"));
        var secondJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(second)).RootElement;
        Assert.Equal("no_change", secondJson.GetProperty("action").GetString());
    }

    [Fact]
    public async Task PbiWriteMeasure_Upsert_IsIdempotent()
    {
        var model = BuildSimpleModel();
        var modelOps = MockModelOps(model);
        var cache = new ModelStateCache(modelOps.Object);
        var capability = new PbiWriteMeasure(modelOps.Object, new DaxExpressionValidator(), cache);

        var payload = Parse(@"{ ""measures"": { ""table"": ""FACT_Sales"", ""name"": ""Total Sales"", ""expression"": ""SUM('FACT_Sales'[Amount])"" } }");
        var first = await capability.HandleAsync(payload);
        var firstJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(first)).RootElement;
        Assert.Equal(1, firstJson.GetProperty("created").GetInt32());

        var second = await capability.HandleAsync(payload);
        var secondJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(second)).RootElement;
        Assert.Equal(1, secondJson.GetProperty("skipped").GetInt32());
    }

    /// <summary>
    /// Regression test for MCP_LIVE_MODEL_AUDIT.md finding C1: the live MCP client stringifies the
    /// "measures" argument into JSON text (verified in the sidecar log:
    /// Arguments: {"measures":"[{\"table\":...}]"}), so the handler must parse a string payload too.
    /// </summary>
    [Fact]
    public async Task PbiWriteMeasure_AcceptsStringifiedMeasuresPayload()
    {
        var model = BuildSimpleModel();
        var modelOps = MockModelOps(model);
        var cache = new ModelStateCache(modelOps.Object);
        var capability = new PbiWriteMeasure(modelOps.Object, new DaxExpressionValidator(), cache);

        var stringifiedArray = "[{\"table\":\"FACT_Sales\",\"name\":\"Total Sales Str\",\"expression\":\"SUM('FACT_Sales'[Amount])\"}]";
        var payload = Parse(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["measures"] = stringifiedArray }));

        var result = await capability.HandleAsync(payload);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(1, json.GetProperty("created").GetInt32());
    }

    /// <summary>Regression test for MCP_LIVE_MODEL_AUDIT.md finding C2 (same client quirk as C1).</summary>
    [Fact]
    public async Task PbiWriteRelationship_AcceptsStringifiedRelationshipsPayload()
    {
        var model = BuildSimpleModel();
        var dim = new Table { Name = "DIM_Date2" };
        dim.Columns.Add(new DataColumn { Name = "DateKey", DataType = DataType.Int64 });
        model.Tables.Add(dim);

        var modelOps = MockModelOps(model);
        var cache = new ModelStateCache(modelOps.Object);
        var capability = new PbiWriteRelationship(modelOps.Object, cache);

        var stringifiedArray = "[{\"fromTable\":\"FACT_Sales\",\"fromColumn\":\"DateKey\",\"toTable\":\"DIM_Date2\",\"toColumn\":\"DateKey\"}]";
        var payload = Parse(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { ["relationships"] = stringifiedArray }));

        var result = await capability.HandleAsync(payload);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal(1, json.GetProperty("created").GetInt32());
    }

    /// <summary>
    /// Regression test for MCP_LIVE_MODEL_AUDIT.md finding H2: new M-sourced tables must get explicit
    /// DataColumns at creation (inferred from Table.TransformColumnTypes here), because the AS engine
    /// never infers M schema headlessly and a 0-column table can never materialize.
    /// </summary>
    [Fact]
    public async Task PbiWriteTable_Create_InfersColumnsFromMExpression()
    {
        var model = new Model();
        var modelOps = MockModelOps(model);
        var cache = new ModelStateCache(modelOps.Object);
        var capability = new PbiWriteTable(modelOps.Object, cache, new AbisWriteRulesValidator());

        var m = "let Source = List.Numbers(0, 3), ToTable = Table.FromList(Source, Splitter.SplitByNothing(), {\"Value\"}, null, ExtraValues.Error), Typed = Table.TransformColumnTypes(ToTable,{{\"Value\", Int64.Type}}), Labeled = Table.AddColumn(Typed, \"Label\", each \"x\", type text) in Labeled";
        var payload = Parse(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["name"] = "ZZ_Inferred",
            ["action"] = "upsert",
            ["process"] = false,
            ["mExpression"] = m
        }));

        var result = await capability.HandleAsync(payload);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal("created", json.GetProperty("action").GetString());

        var table = model.Tables["ZZ_Inferred"];
        var valueCol = Assert.IsType<DataColumn>(table.Columns["Value"]);
        Assert.Equal(DataType.Int64, valueCol.DataType);
        Assert.Equal("Value", valueCol.SourceColumn);
        var labelCol = Assert.IsType<DataColumn>(table.Columns["Label"]);
        Assert.Equal(DataType.String, labelCol.DataType);
        // With real columns defined, schemaMaterialized/columnCount must reflect them immediately.
        Assert.Equal(2, json.GetProperty("columnCount").GetInt32());
        Assert.True(json.GetProperty("schemaMaterialized").GetBoolean());
    }

    /// <summary>Explicit column specs must win over M inference (H2 escape hatch for un-inferable M).</summary>
    [Fact]
    public async Task PbiWriteTable_Create_UsesExplicitColumnsOverInference()
    {
        var model = new Model();
        var modelOps = MockModelOps(model);
        var cache = new ModelStateCache(modelOps.Object);
        var capability = new PbiWriteTable(modelOps.Object, cache, new AbisWriteRulesValidator());

        var payload = Parse(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["name"] = "ZZ_Explicit",
            ["action"] = "upsert",
            ["process"] = false,
            ["mExpression"] = "let Source = GetOpaqueTable() in Source",
            ["columns"] = new object[]
            {
                new Dictionary<string, object> { ["name"] = "Id", ["dataType"] = "Int64" },
                new Dictionary<string, object> { ["name"] = "Amount", ["dataType"] = "Double", ["sourceColumn"] = "AmountRaw" }
            }
        }));

        var result = await capability.HandleAsync(payload);
        var json = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result)).RootElement;
        Assert.True(json.GetProperty("success").GetBoolean());

        var table = model.Tables["ZZ_Explicit"];
        Assert.Equal(DataType.Int64, ((DataColumn)table.Columns["Id"]).DataType);
        var amount = (DataColumn)table.Columns["Amount"];
        Assert.Equal(DataType.Double, amount.DataType);
        Assert.Equal("AmountRaw", amount.SourceColumn);
    }

    [Fact]
    public async Task PbiWriteRelationship_Upsert_IsIdempotent()
    {
        var model = BuildSimpleModel();
        var dim = new Table { Name = "DIM_Date" };
        dim.Columns.Add(new DataColumn { Name = "DateKey", DataType = DataType.Int64 });
        model.Tables.Add(dim);

        var modelOps = MockModelOps(model);
        var cache = new ModelStateCache(modelOps.Object);
        var capability = new PbiWriteRelationship(modelOps.Object, cache);

        var payload = Parse(@"{ ""relationships"": { ""fromTable"": ""FACT_Sales"", ""fromColumn"": ""DateKey"", ""toTable"": ""DIM_Date"", ""toColumn"": ""DateKey"" } }");
        var first = await capability.HandleAsync(payload);
        var firstJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(first)).RootElement;
        Assert.Equal(1, firstJson.GetProperty("created").GetInt32());

        var second = await capability.HandleAsync(payload);
        var secondJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(second)).RootElement;
        Assert.Equal(1, secondJson.GetProperty("skipped").GetInt32());
    }

    private static Mock<IModelOperations> MockModelOps(Model model)
    {
        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.EnsureConnected());
        modelOps.Setup(m => m.RefreshModel());
        modelOps.Setup(m => m.GetModel()).Returns(model);
        modelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        return modelOps;
    }

    private static Model BuildSimpleModel()
    {
        var model = new Model();
        model.Culture = "en-US";
        var fact = new Table { Name = "FACT_Sales" };
        fact.Columns.Add(new DataColumn { Name = "DateKey", DataType = DataType.Int64 });
        fact.Columns.Add(new DataColumn { Name = "Amount", DataType = DataType.Double });
        model.Tables.Add(fact);
        return model;
    }
}
