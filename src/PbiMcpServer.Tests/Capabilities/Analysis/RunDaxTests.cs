using System.Data;
using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Analysis;

public class RunDaxTests
{
    private readonly Mock<DaxQueryService> _daxServiceMock;
    private readonly RunDax _capability;

    public RunDaxTests()
    {
        _daxServiceMock = new Mock<DaxQueryService>(new TomConnectionManager(), null);
        _capability = new RunDax(_daxServiceMock.Object, null, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.runDax", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnError_WhenMissingQuery()
    {
        using var doc = JsonDocument.Parse("{}");
        var parameters = doc.RootElement;

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.False(root.GetProperty("success").GetBoolean());
        Assert.Equal("Missing required parameter: query.", root.GetProperty("error").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnError_WhenQueryDoesNotStartWithEvaluateOrDefine()
    {
        using var doc = JsonDocument.Parse("{\"query\":\"SELECT * FROM Foo\"}");
        var parameters = doc.RootElement;

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.False(root.GetProperty("success").GetBoolean());
        Assert.Equal("DAX query must start with EVALUATE or DEFINE.", root.GetProperty("error").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldExecuteTopnQuery_AndApplyMaxRows()
    {
        using var doc = JsonDocument.Parse("{\"query\":\"EVALUATE TOPN(5, 'DBI_MEASURES')\",\"maxRows\":1}");
        var parameters = doc.RootElement;

        var dataTable = new DataTable();
        dataTable.Columns.Add("dummy", typeof(int));
        dataTable.Rows.Add(1);
        dataTable.Rows.Add(2);

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(1, root.GetProperty("rowCount").GetInt32());
        Assert.True(root.GetProperty("truncated").GetBoolean());
        Assert.Equal("dummy", root.GetProperty("columns")[0].GetString());
        Assert.Equal(1, root.GetProperty("rows")[0].GetProperty("dummy").GetInt32());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldExecuteSelectColumnsProfilingQuery()
    {
        using var doc = JsonDocument.Parse("{\"query\":\"EVALUATE SELECTCOLUMNS(TOPN(5, 'ref_date'), \\\"date\\\", [date], \\\"month_name\\\", [month_name])\"}");
        var parameters = doc.RootElement;

        var dataTable = new DataTable();
        dataTable.Columns.Add("date", typeof(DateTime));
        dataTable.Columns.Add("month_name", typeof(string));
        dataTable.Rows.Add(new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Utc), "January");
        dataTable.Rows.Add(new DateTime(2024, 2, 1, 0, 0, 0, DateTimeKind.Utc), "February");

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(2, root.GetProperty("rowCount").GetInt32());
        Assert.False(root.GetProperty("truncated").GetBoolean());
        Assert.Equal("date", root.GetProperty("columns")[0].GetString());
        Assert.Equal("month_name", root.GetProperty("columns")[1].GetString());
        Assert.Equal("January", root.GetProperty("rows")[0].GetProperty("month_name").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldExecuteSummarizeColumnsQuery()
    {
        using var doc = JsonDocument.Parse("{\"query\":\"EVALUATE SUMMARIZECOLUMNS('ref_date'[year], \\\"RowCount\\\", COUNTROWS('ref_date'))\"}");
        var parameters = doc.RootElement;

        var dataTable = new DataTable();
        dataTable.Columns.Add("ref_date[year]", typeof(int));
        dataTable.Columns.Add("RowCount", typeof(long));
        dataTable.Rows.Add(2024, 366L);
        dataTable.Rows.Add(2025, 365L);

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(2, root.GetProperty("rowCount").GetInt32());
        Assert.Equal("ref_date[year]", root.GetProperty("columns")[0].GetString());
        Assert.Equal("RowCount", root.GetProperty("columns")[1].GetString());
        Assert.Equal(366, root.GetProperty("rows")[0].GetProperty("RowCount").GetInt64());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldExecuteFilterQuery()
    {
        using var doc = JsonDocument.Parse("{\"query\":\"EVALUATE FILTER('ref_status_result', [STATUS_CODE] = \\\"A\\\")\"}");
        var parameters = doc.RootElement;

        var dataTable = new DataTable();
        dataTable.Columns.Add("STATUS_ID", typeof(int));
        dataTable.Columns.Add("STATUS_CODE", typeof(string));
        dataTable.Columns.Add("STATUS_DESCRIPTION", typeof(string));
        dataTable.Rows.Add(1, "A", "Authorized");

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(1, root.GetProperty("rowCount").GetInt32());
        Assert.Equal("Authorized", root.GetProperty("rows")[0].GetProperty("STATUS_DESCRIPTION").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldHandleNullValues()
    {
        using var doc = JsonDocument.Parse("{\"query\":\"EVALUATE TOPN(2, FILTER('ref_result_old', ISBLANK([ENTRY])))\"}");
        var parameters = doc.RootElement;

        var dataTable = new DataTable();
        dataTable.Columns.Add("RESULT_ID", typeof(long));
        dataTable.Columns.Add("ENTRY", typeof(string));
        dataTable.Columns.Add("FORMATTED_ENTRY", typeof(string));
        dataTable.Rows.Add(123L, DBNull.Value, DBNull.Value);
        dataTable.Rows.Add(456L, DBNull.Value, DBNull.Value);

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(2, root.GetProperty("rowCount").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("rows")[0].GetProperty("ENTRY").ValueKind);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldHandleRelatedFunction()
    {
        using var doc = JsonDocument.Parse("{\"query\":\"EVALUATE TOPN(2, SELECTCOLUMNS('ref_result_old', \\\"ID\\\", [RESULT_ID], \\\"Status\\\", RELATED('ref_status_result'[STATUS_DESCRIPTION])))\"}");
        var parameters = doc.RootElement;

        var dataTable = new DataTable();
        dataTable.Columns.Add("ID", typeof(long));
        dataTable.Columns.Add("Status", typeof(string));
        dataTable.Rows.Add(489548L, "Not entered");
        dataTable.Rows.Add(489551L, "Not entered");

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(2, root.GetProperty("rowCount").GetInt32());
        Assert.Equal("Not entered", root.GetProperty("rows")[0].GetProperty("Status").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldHandleEmptyResults()
    {
        using var doc = JsonDocument.Parse("{\"query\":\"EVALUATE FILTER('ref_status_result', [STATUS_ID] = -999)\"}");
        var parameters = doc.RootElement;

        var dataTable = new DataTable();
        dataTable.Columns.Add("STATUS_ID", typeof(int));
        dataTable.Columns.Add("STATUS_CODE", typeof(string));

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        Assert.Equal(0, root.GetProperty("rowCount").GetInt32());
        Assert.Equal(0, root.GetProperty("rows").GetArrayLength());
    }
}

