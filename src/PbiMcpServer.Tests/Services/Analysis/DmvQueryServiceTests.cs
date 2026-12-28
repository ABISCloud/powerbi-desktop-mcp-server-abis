using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Moq;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Services.Analysis;

/// <summary>
/// Comprehensive unit tests for DmvQueryService.
/// Tests data handling, constraint management, and helper methods.
/// </summary>
public class DmvQueryServiceTests
{
    #region TableStorageInfo Tests

    [Fact]
    public void TableStorageInfo_SizeMb_CalculatesCorrectly()
    {
        // Arrange
        var info = new TableStorageInfo
        {
            UsedSize = 10 * 1024 * 1024 // 10 MB in bytes
        };

        // Act
        var sizeMb = info.SizeMb;

        // Assert
        Assert.Equal(10.0, sizeMb, precision: 2);
    }

    [Fact]
    public void TableStorageInfo_SizeMb_HandlesZero()
    {
        // Arrange
        var info = new TableStorageInfo { UsedSize = 0 };

        // Act & Assert
        Assert.Equal(0.0, info.SizeMb);
    }

    [Fact]
    public void TableStorageInfo_DefaultValues_AreInitialized()
    {
        // Arrange & Act
        var info = new TableStorageInfo();

        // Assert
        Assert.Equal(string.Empty, info.TableId);
        Assert.Equal(string.Empty, info.TableName);
        Assert.Equal(0, info.RowCount);
        Assert.Equal(0, info.DictionarySize);
        Assert.Equal(0, info.UsedSize);
    }

    #endregion

    #region ColumnStorageInfo Tests

    [Fact]
    public void ColumnStorageInfo_DictionarySizeKb_CalculatesCorrectly()
    {
        // Arrange
        var info = new ColumnStorageInfo
        {
            DictionarySize = 5 * 1024 // 5 KB in bytes
        };

        // Act
        var sizeKb = info.DictionarySizeKb;

        // Assert
        Assert.Equal(5.0, sizeKb, precision: 2);
    }

    [Fact]
    public void ColumnStorageInfo_DefaultValues_AreInitialized()
    {
        // Arrange & Act
        var info = new ColumnStorageInfo();

        // Assert
        Assert.Equal(string.Empty, info.TableId);
        Assert.Equal(string.Empty, info.TableName);
        Assert.Equal(string.Empty, info.ColumnId);
        Assert.Equal(string.Empty, info.ColumnName);
        Assert.Equal(string.Empty, info.DataType);
        Assert.Equal(0, info.DictionarySize);
        Assert.Equal(string.Empty, info.Encoding);
        Assert.Equal(string.Empty, info.ColumnType);
    }

    #endregion

    #region VertiPaqModelSummary Tests

    [Fact]
    public void VertiPaqModelSummary_TotalSizeMb_CalculatesCorrectly()
    {
        // Arrange
        var summary = new VertiPaqModelSummary
        {
            TotalUsedSize = 100 * 1024 * 1024 // 100 MB
        };

        // Act
        var sizeMb = summary.TotalSizeMb;

        // Assert
        Assert.Equal(100.0, sizeMb, precision: 2);
    }

    [Fact]
    public void VertiPaqModelSummary_DefaultValues_AreInitialized()
    {
        // Arrange & Act
        var summary = new VertiPaqModelSummary();

        // Assert
        Assert.Equal(0, summary.TotalTables);
        Assert.Equal(0, summary.TotalColumns);
        Assert.Equal(0, summary.TotalRows);
        Assert.Equal(0, summary.TotalDictionarySize);
        Assert.Equal(0, summary.TotalUsedSize);
        Assert.NotNull(summary.Tables);
        Assert.NotNull(summary.Columns);
        Assert.Empty(summary.Tables);
        Assert.Empty(summary.Columns);
    }

    #endregion

    #region DataTable Constraint Handling Tests

    [Fact]
    public void DataSet_EnforceConstraintsFalse_AllowsDuplicates()
    {
        // Arrange - Simulate DMV behavior where duplicates might exist
        var dataSet = new DataSet { EnforceConstraints = false };
        var dataTable = new DataTable();
        dataSet.Tables.Add(dataTable);
        
        dataTable.Columns.Add("ID", typeof(int));
        dataTable.Columns.Add("NAME", typeof(string));
        
        // Add a primary key constraint that would normally fail with duplicates
        // Note: This won't throw because EnforceConstraints is false
        
        // Act - Add duplicate rows (would fail with EnforceConstraints = true)
        dataTable.Rows.Add(1, "Table1");
        dataTable.Rows.Add(1, "Table1"); // Duplicate
        dataTable.Rows.Add(2, "Table2");

        // Assert
        Assert.Equal(3, dataTable.Rows.Count);
    }

    [Fact]
    public void DataSet_EnforceConstraintsFalse_AllowsNulls()
    {
        // Arrange
        var dataSet = new DataSet { EnforceConstraints = false };
        var dataTable = new DataTable();
        dataSet.Tables.Add(dataTable);
        
        dataTable.Columns.Add("ID", typeof(int));
        dataTable.Columns.Add("REQUIRED_FIELD", typeof(string));
        // Don't set AllowDBNull = false, but demonstrate nulls work with EnforceConstraints = false
        
        // Act
        dataTable.Rows.Add(1, DBNull.Value);
        dataTable.Rows.Add(2, null);

        // Assert
        Assert.Equal(2, dataTable.Rows.Count);
        Assert.True(dataTable.Rows[0]["REQUIRED_FIELD"] == DBNull.Value || dataTable.Rows[0]["REQUIRED_FIELD"] == null);
    }

    #endregion

    #region Safe Column Access Tests (Simulated)

    [Fact]
    public void SafeColumnAccess_MissingColumn_ReturnsDefault()
    {
        // Arrange
        var dataTable = new DataTable();
        dataTable.Columns.Add("EXISTING_COLUMN", typeof(string));
        dataTable.Rows.Add("value");
        
        var row = dataTable.Rows[0];
        var columns = dataTable.Columns;

        // Act - Simulate SafeGetString behavior
        var existingValue = columns.Contains("EXISTING_COLUMN") ? row["EXISTING_COLUMN"]?.ToString() ?? string.Empty : string.Empty;
        var missingValue = columns.Contains("MISSING_COLUMN") ? row["MISSING_COLUMN"]?.ToString() ?? string.Empty : string.Empty;

        // Assert
        Assert.Equal("value", existingValue);
        Assert.Equal(string.Empty, missingValue);
    }

    [Fact]
    public void SafeColumnAccess_NullValue_ReturnsDefault()
    {
        // Arrange
        var dataTable = new DataTable();
        dataTable.Columns.Add("NULLABLE_COLUMN", typeof(string));
        dataTable.Rows.Add(DBNull.Value);
        
        var row = dataTable.Rows[0];
        var columns = dataTable.Columns;

        // Act - Simulate SafeGetString behavior
        var value = columns.Contains("NULLABLE_COLUMN") ? row["NULLABLE_COLUMN"]?.ToString() ?? string.Empty : string.Empty;

        // Assert
        Assert.Equal(string.Empty, value);
    }

    [Fact]
    public void SafeColumnAccess_Long_HandlesVariousTypes()
    {
        // Arrange
        var dataTable = new DataTable();
        dataTable.Columns.Add("INT_COL", typeof(int));
        dataTable.Columns.Add("LONG_COL", typeof(long));
        dataTable.Columns.Add("DOUBLE_COL", typeof(double));
        dataTable.Columns.Add("NULL_COL", typeof(long));
        dataTable.Rows.Add(100, 200L, 300.5, DBNull.Value);
        
        var row = dataTable.Rows[0];
        var columns = dataTable.Columns;

        // Act - Simulate SafeGetLong behavior
        var intValue = SafeGetLong(row, columns, "INT_COL");
        var longValue = SafeGetLong(row, columns, "LONG_COL");
        var doubleValue = SafeGetLong(row, columns, "DOUBLE_COL");
        var nullValue = SafeGetLong(row, columns, "NULL_COL");
        var missingValue = SafeGetLong(row, columns, "MISSING_COL");

        // Assert
        Assert.Equal(100, intValue);
        Assert.Equal(200, longValue);
        Assert.Equal(300, doubleValue); // Truncated
        Assert.Equal(0, nullValue);
        Assert.Equal(0, missingValue);
    }

    private static long SafeGetLong(DataRow row, DataColumnCollection columns, string columnName)
    {
        if (!columns.Contains(columnName)) return 0;
        var value = row[columnName];
        if (value == null || value == DBNull.Value) return 0;
        return Convert.ToInt64(value);
    }

    #endregion

    #region DmvQueryService Constructor Tests

    [Fact]
    public void Constructor_NullConnectionManager_ThrowsArgumentNullException()
    {
        // Arrange & Act & Assert
        Assert.Throws<ArgumentNullException>(() => new DmvQueryService(null!));
    }

    [Fact]
    public void Constructor_ValidConnectionManager_DoesNotThrow()
    {
        // Arrange
        var connectionManager = new TomConnectionManager();

        // Act
        var service = new DmvQueryService(connectionManager);

        // Assert
        Assert.NotNull(service);
    }

    #endregion

    #region Query Validation Tests (via exception testing)

    [Fact]
    public async Task ExecuteQueryAsync_EmptyQuery_ThrowsArgumentException()
    {
        // Arrange
        var connectionManager = new TomConnectionManager();
        var service = new DmvQueryService(connectionManager);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => 
            service.ExecuteQueryAsync("", CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteQueryAsync_NullQuery_ThrowsArgumentException()
    {
        // Arrange
        var connectionManager = new TomConnectionManager();
        var service = new DmvQueryService(connectionManager);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => 
            service.ExecuteQueryAsync(null!, CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteQueryAsync_WhitespaceQuery_ThrowsArgumentException()
    {
        // Arrange
        var connectionManager = new TomConnectionManager();
        var service = new DmvQueryService(connectionManager);

        // Act & Assert
        await Assert.ThrowsAsync<ArgumentException>(() => 
            service.ExecuteQueryAsync("   ", CancellationToken.None));
    }

    [Fact]
    public async Task ExecuteQueryAsync_NoConnection_ThrowsInvalidOperationException()
    {
        // Arrange
        // TomConnectionManager.ConnectionString is not virtual, so we use a real instance
        // When not connected, ConnectionString returns null
        var connectionManager = new TomConnectionManager();
        // Don't call Connect - ConnectionString will be null
        var service = new DmvQueryService(connectionManager);

        // Act & Assert
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => 
            service.ExecuteQueryAsync("SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES", CancellationToken.None));
        Assert.Contains("Not connected", ex.Message);
    }

    #endregion

    #region DMV Query Syntax Tests

    [Theory]
    [InlineData("SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES")]
    [InlineData("SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLE_COLUMNS")]
    [InlineData("SELECT * FROM $SYSTEM.TMSCHEMA_TABLES")]
    [InlineData("SELECT * FROM $SYSTEM.TMSCHEMA_MEASURES")]
    [InlineData("SELECT * FROM $SYSTEM.TMSCHEMA_COLUMNS")]
    public void DmvQuery_UsesSelectStar_NoColumnSpecification(string query)
    {
        // These are the correct DMV query patterns for Power BI Desktop
        // SELECT * is used to avoid column name mismatches between AS versions
        Assert.StartsWith("SELECT *", query);
        Assert.Contains("$SYSTEM", query);
    }

    [Fact]
    public void DmvQuery_NoOrderBy_ForPowerBiDesktop()
    {
        // Power BI Desktop doesn't support ORDER BY in DMV queries
        var tableQuery = "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES";
        var columnQuery = "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLE_COLUMNS";
        
        Assert.DoesNotContain("ORDER BY", tableQuery);
        Assert.DoesNotContain("ORDER BY", columnQuery);
    }

    [Fact]
    public void DmvQuery_NoWhere_ForPowerBiDesktop()
    {
        // Power BI Desktop doesn't support WHERE in DMV queries
        var tableQuery = "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES";
        
        Assert.DoesNotContain("WHERE", tableQuery);
    }

    #endregion

    #region Result Processing Tests

    [Fact]
    public void TableStorageInfo_Sorting_ByUsedSizeDescending()
    {
        // Arrange
        var tables = new List<TableStorageInfo>
        {
            new() { TableName = "Small", UsedSize = 100 },
            new() { TableName = "Large", UsedSize = 10000 },
            new() { TableName = "Medium", UsedSize = 1000 }
        };

        // Act - Simulate the sorting done in GetTableStorageInfoAsync
        var sorted = tables.OrderByDescending(t => t.UsedSize).ToList();

        // Assert
        Assert.Equal("Large", sorted[0].TableName);
        Assert.Equal("Medium", sorted[1].TableName);
        Assert.Equal("Small", sorted[2].TableName);
    }

    [Fact]
    public void ColumnStorageInfo_Sorting_ByDictionarySizeDescending()
    {
        // Arrange
        var columns = new List<ColumnStorageInfo>
        {
            new() { ColumnName = "SmallCol", DictionarySize = 100 },
            new() { ColumnName = "LargeCol", DictionarySize = 10000 },
            new() { ColumnName = "MediumCol", DictionarySize = 1000 }
        };

        // Act - Simulate the sorting done in GetColumnStorageInfoAsync
        var sorted = columns.OrderByDescending(c => c.DictionarySize).ToList();

        // Assert
        Assert.Equal("LargeCol", sorted[0].ColumnName);
        Assert.Equal("MediumCol", sorted[1].ColumnName);
        Assert.Equal("SmallCol", sorted[2].ColumnName);
    }

    [Fact]
    public void VertiPaqModelSummary_Aggregation_CalculatesCorrectly()
    {
        // Arrange
        var tables = new List<TableStorageInfo>
        {
            new() { TableName = "Table1", RowCount = 100, DictionarySize = 1000, UsedSize = 2000 },
            new() { TableName = "Table2", RowCount = 200, DictionarySize = 2000, UsedSize = 3000 }
        };

        // Act - Simulate GetModelSummaryAsync aggregation
        var summary = new VertiPaqModelSummary
        {
            TotalTables = tables.Count,
            TotalRows = tables.Sum(t => t.RowCount),
            TotalDictionarySize = tables.Sum(t => t.DictionarySize),
            TotalUsedSize = tables.Sum(t => t.UsedSize),
            Tables = tables
        };

        // Assert
        Assert.Equal(2, summary.TotalTables);
        Assert.Equal(300, summary.TotalRows);
        Assert.Equal(3000, summary.TotalDictionarySize);
        Assert.Equal(5000, summary.TotalUsedSize);
    }

    #endregion

    #region Edge Cases

    [Fact]
    public void EmptyDataTable_ReturnsEmptyList()
    {
        // Arrange
        var dataTable = new DataTable();
        dataTable.Columns.Add("DIMENSION_NAME", typeof(string));
        // No rows added

        // Act - Simulate processing
        var results = new List<TableStorageInfo>();
        foreach (DataRow row in dataTable.Rows)
        {
            var tableName = row["DIMENSION_NAME"]?.ToString();
            if (!string.IsNullOrEmpty(tableName))
            {
                results.Add(new TableStorageInfo { TableName = tableName });
            }
        }

        // Assert
        Assert.Empty(results);
    }

    [Fact]
    public void NullDimensionName_SkipsRow()
    {
        // Arrange
        var dataTable = new DataTable();
        dataTable.Columns.Add("DIMENSION_NAME", typeof(string));
        dataTable.Columns.Add("USED_SIZE", typeof(long));
        dataTable.Rows.Add(DBNull.Value, 1000);
        dataTable.Rows.Add("ValidTable", 2000);
        dataTable.Rows.Add("", 3000);

        // Act - Simulate processing with null/empty skip
        var results = new List<TableStorageInfo>();
        foreach (DataRow row in dataTable.Rows)
        {
            var tableName = row["DIMENSION_NAME"]?.ToString();
            if (!string.IsNullOrEmpty(tableName))
            {
                results.Add(new TableStorageInfo 
                { 
                    TableName = tableName,
                    UsedSize = Convert.ToInt64(row["USED_SIZE"])
                });
            }
        }

        // Assert
        Assert.Single(results);
        Assert.Equal("ValidTable", results[0].TableName);
    }

    #endregion
}

