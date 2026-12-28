using System.Data;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Services.Analysis;

public class DaxQueryServiceTests
{
    private sealed class TestDaxQueryService : DaxQueryService
    {
        private readonly DataTable _table;

        public TestDaxQueryService(DataTable table)
            : base(new TomConnectionManager(), null)
        {
            _table = table;
        }

        public override Task<DataTable> ExecuteQueryAsync(string query, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(_table);
        }
    }

    [Fact(Timeout = 5000)]
    public async Task GetTableCardinalityAsync_ShouldParseDistinctCounts()
    {
        var dataTable = new DataTable();
        dataTable.Columns.Add("__row_count", typeof(long));
        dataTable.Columns.Add("ColA", typeof(long));
        dataTable.Columns.Add("ColB", typeof(long));
        dataTable.Rows.Add(100L, 100L, 5L);

        var service = new TestDaxQueryService(dataTable);
        var result = await service.GetTableCardinalityAsync("TestTable", new[] { "ColA", "ColB" });

        Assert.Equal("TestTable", result.TableName);
        Assert.Equal(100L, result.RowCount);
        Assert.Equal(2, result.ColumnDistinctCounts.Count);
        Assert.Equal(100L, result.ColumnDistinctCounts["ColA"]);
        Assert.Equal(5L, result.ColumnDistinctCounts["ColB"]);
    }

    [Fact(Timeout = 5000)]
    public async Task GetTableCardinalityAsync_ShouldThrow_WhenNoColumnsProvided()
    {
        var dataTable = new DataTable();
        var service = new TestDaxQueryService(dataTable);

        await Assert.ThrowsAsync<ArgumentException>(() =>
            service.GetTableCardinalityAsync("TestTable", Array.Empty<string>()));
    }
}
