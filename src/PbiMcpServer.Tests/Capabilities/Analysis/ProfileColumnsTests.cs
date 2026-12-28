using System.Data;
using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Analysis;

public class ProfileColumnsTests
{
    private readonly Mock<DaxQueryService> _daxServiceMock;
    private readonly ProfileColumns _capability;

    public ProfileColumnsTests()
    {
        _daxServiceMock = new Mock<DaxQueryService>(new TomConnectionManager(), null);
        _capability = new ProfileColumns(_daxServiceMock.Object, null);
    }

    [Fact(Timeout = 5000)]
    public void Name_ShouldBeCorrect()
    {
        Assert.Equal("model.profileColumns", _capability.Name);
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldReturnError_WhenMissingTables()
    {
        using var doc = JsonDocument.Parse("{}");
        var parameters = doc.RootElement;

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.False(root.GetProperty("success").GetBoolean());
        Assert.Equal("Missing required parameter: tables (array of table names).", root.GetProperty("error").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldProfileMultipleTables()
    {
        using var doc = JsonDocument.Parse("{\"tables\":[\"Table1\",\"Table2\"],\"topN\":3}");
        var parameters = doc.RootElement;

        // Mock Table1 with integer column
        var dataTable1 = new DataTable();
        dataTable1.Columns.Add("id", typeof(int));
        dataTable1.Columns.Add("name", typeof(string));
        dataTable1.Rows.Add(1, "Alice");
        dataTable1.Rows.Add(2, "Bob");
        dataTable1.Rows.Add(3, "Charlie");

        // Mock Table2 with datetime column
        var dataTable2 = new DataTable();
        dataTable2.Columns.Add("date", typeof(DateTime));
        dataTable2.Columns.Add("amount", typeof(decimal));
        dataTable2.Rows.Add(new DateTime(2024, 1, 1), 100.50m);
        dataTable2.Rows.Add(new DateTime(2024, 2, 1), 200.75m);

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync("EVALUATE TOPN(3, 'Table1')", It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable1);

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync("EVALUATE TOPN(3, 'Table2')", It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable2);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        
        var summary = root.GetProperty("summary");
        Assert.Equal(2, summary.GetProperty("totalTables").GetInt32());
        Assert.Equal(2, summary.GetProperty("profiledTables").GetInt32());
        Assert.Equal(4, summary.GetProperty("totalColumns").GetInt32()); // 2 + 2

        var tables = root.GetProperty("tables");
        Assert.Equal(2, tables.GetArrayLength());
        
        // Verify Table1
        var table1 = tables[0];
        Assert.Equal("Table1", table1.GetProperty("tableName").GetString());
        Assert.Equal(2, table1.GetProperty("totalColumns").GetInt32());
        
        var table1Columns = table1.GetProperty("columns");
        Assert.Equal(2, table1Columns.GetArrayLength());
        
        var idColumn = table1Columns[0];
        Assert.Equal("id", idColumn.GetProperty("name").GetString());
        Assert.Equal("int32", idColumn.GetProperty("tomType").GetString());
        Assert.Equal("integer", idColumn.GetProperty("inferredType").GetString());
        Assert.False(idColumn.GetProperty("typeMismatch").GetBoolean());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldDetectTypeMismatch_WhenInferredTypeDiffersFromTom()
    {
        using var doc = JsonDocument.Parse("{\"tables\":[\"MismatchTable\"],\"topN\":2}");
        var parameters = doc.RootElement;

        // TOM says it's a string, but values are actually integers
        var dataTable = new DataTable();
        dataTable.Columns.Add("suspicious_column", typeof(string));
        dataTable.Rows.Add("123");
        dataTable.Rows.Add("456");

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync("EVALUATE TOPN(2, 'MismatchTable')", It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        
        var summary = root.GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("typeMismatches").GetInt32());

        var tables = root.GetProperty("tables");
        var table = tables[0];
        var columns = table.GetProperty("columns");
        var column = columns[0];
        
        Assert.Equal("string", column.GetProperty("tomType").GetString());
        Assert.Equal("integer", column.GetProperty("inferredType").GetString());
        Assert.True(column.GetProperty("typeMismatch").GetBoolean());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldHandleEmptyTable_Gracefully()
    {
        using var doc = JsonDocument.Parse("{\"tables\":[\"EmptyTable\"],\"topN\":5}");
        var parameters = doc.RootElement;

        var emptyDataTable = new DataTable();
        emptyDataTable.Columns.Add("id", typeof(int));
        // No rows added

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync("EVALUATE TOPN(5, 'EmptyTable')", It.IsAny<CancellationToken>()))
            .ReturnsAsync(emptyDataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        
        var summary = root.GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("totalTables").GetInt32());
        Assert.Equal(1, summary.GetProperty("profiledTables").GetInt32()); // Empty table IS included in response
        Assert.Equal(1, summary.GetProperty("totalColumns").GetInt32()); // Has 1 column (id)
        Assert.Equal(0, summary.GetProperty("profiledColumns").GetInt32()); // But 0 columns with data
        
        // Verify empty table appears in response
        var tables = root.GetProperty("tables");
        Assert.Equal(1, tables.GetArrayLength());
        var table = tables[0];
        Assert.Equal("EmptyTable", table.GetProperty("tableName").GetString());
        Assert.Equal(0, table.GetProperty("columns").GetArrayLength()); // Empty columns array
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldContinueOnFailure_BestEffort()
    {
        using var doc = JsonDocument.Parse("{\"tables\":[\"GoodTable\",\"BadTable\"],\"topN\":2}");
        var parameters = doc.RootElement;

        var goodDataTable = new DataTable();
        goodDataTable.Columns.Add("value", typeof(int));
        goodDataTable.Rows.Add(42);

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync("EVALUATE TOPN(2, 'GoodTable')", It.IsAny<CancellationToken>()))
            .ReturnsAsync(goodDataTable);

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync("EVALUATE TOPN(2, 'BadTable')", It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("Table not found"));

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        
        var tables = root.GetProperty("tables");
        Assert.Equal(2, tables.GetArrayLength());
        
        // GoodTable should succeed
        var goodTable = tables[0];
        Assert.Equal("GoodTable", goodTable.GetProperty("tableName").GetString());
        Assert.Equal(1, goodTable.GetProperty("totalColumns").GetInt32());
        
        // BadTable should have error
        var badTable = tables[1];
        Assert.Equal("BadTable", badTable.GetProperty("tableName").GetString());
        Assert.True(badTable.TryGetProperty("error", out var error));
        Assert.Contains("Table not found", error.GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task HandleAsync_ShouldIncludePreview_WhenRequested()
    {
        using var doc = JsonDocument.Parse("{\"tables\":[\"PreviewTable\"],\"topN\":2,\"includeTablePreview\":true}");
        var parameters = doc.RootElement;

        var dataTable = new DataTable();
        dataTable.Columns.Add("id", typeof(int));
        dataTable.Columns.Add("name", typeof(string));
        dataTable.Rows.Add(1, "Test1");
        dataTable.Rows.Add(2, "Test2");

        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync("EVALUATE TOPN(2, 'PreviewTable')", It.IsAny<CancellationToken>()))
            .ReturnsAsync(dataTable);

        var result = await _capability.HandleAsync(parameters);

        Assert.NotNull(result);
        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());
        
        var tables = root.GetProperty("tables");
        var table = tables[0];
        
        Assert.True(table.TryGetProperty("preview", out var preview));
        Assert.Equal(2, preview.GetArrayLength());
        
        var row1 = preview[0];
        Assert.Equal(1, row1.GetProperty("id").GetInt32());
        Assert.Equal("Test1", row1.GetProperty("name").GetString());
    }
}
