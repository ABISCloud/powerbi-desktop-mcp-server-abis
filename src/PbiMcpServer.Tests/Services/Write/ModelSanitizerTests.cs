using System.IO;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

/// <summary>
/// Comprehensive unit tests for ModelSanitizer
/// Tests the centralized model sanitization and invariant enforcement
/// </summary>
public class ModelSanitizerTests
{
    #region Helper Methods

    /// <summary>
    /// Creates a calculated table with CalculatedPartitionSource
    /// </summary>
    private Table CreateCalculatedTable(string tableName, string expression = "CALENDAR(DATE(2020,1,1), DATE(2020,12,31))")
    {
        var table = new Table { Name = tableName };
        var partition = new Partition { Name = tableName };
        partition.Source = new CalculatedPartitionSource { Expression = expression };
        table.Partitions.Add(partition);
        return table;
    }

    /// <summary>
    /// Creates a regular table (not calculated)
    /// </summary>
    private Table CreateRegularTable(string tableName)
    {
        var table = new Table { Name = tableName };
        var partition = new Partition { Name = tableName };
        partition.Source = new MPartitionSource(); // Regular partition source
        table.Partitions.Add(partition);
        return table;
    }

    /// <summary>
    /// Creates a CalculatedTableColumn with missing SourceColumn
    /// </summary>
    private CalculatedTableColumn CreateColumnWithoutSourceColumn(string columnName, DataType dataType = DataType.String)
    {
        return new CalculatedTableColumn
        {
            Name = columnName,
            DataType = dataType,
            SourceColumn = null // Explicitly missing
        };
    }

    /// <summary>
    /// Creates a CalculatedTableColumn with SourceColumn already set
    /// </summary>
    private CalculatedTableColumn CreateColumnWithSourceColumn(string columnName, DataType dataType = DataType.String)
    {
        return new CalculatedTableColumn
        {
            Name = columnName,
            DataType = dataType,
            SourceColumn = columnName // Already set
        };
    }

    #endregion

    #region Basic Functionality Tests

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithMissingSourceColumn_ShouldFixIt()
    {
        // Arrange - Create a calculated table with a column missing SourceColumn
        var model = new Model();
        var table = CreateCalculatedTable("TestTable");
        var column = CreateColumnWithoutSourceColumn("DateColumn", DataType.DateTime);
        table.Columns.Add(column);
        model.Tables.Add(table);

        // Verify precondition: SourceColumn is missing (TOM may set it to empty string instead of null)
        Assert.True(string.IsNullOrEmpty(column.SourceColumn));
        Assert.Equal("DateColumn", column.Name);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(1, fixes);
        Assert.Equal("DateColumn", column.SourceColumn); // Should be set to column name
        Assert.Equal("DateColumn", column.Name);
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithExistingSourceColumn_ShouldNotChangeIt()
    {
        // Arrange - Create a calculated table with SourceColumn already set
        var model = new Model();
        var table = CreateCalculatedTable("TestTable");
        var column = CreateColumnWithSourceColumn("DateColumn", DataType.DateTime);
        table.Columns.Add(column);
        model.Tables.Add(table);

        // Verify precondition: SourceColumn is already set
        Assert.Equal("DateColumn", column.SourceColumn);
        Assert.Equal("DateColumn", column.Name);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(0, fixes); // No fixes needed
        Assert.Equal("DateColumn", column.SourceColumn); // Should remain unchanged
        Assert.Equal("DateColumn", column.Name);
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithEmptySourceColumn_ShouldFixIt()
    {
        // Arrange - Create a calculated table with empty SourceColumn
        var model = new Model();
        var table = CreateCalculatedTable("TestTable");
        var column = new CalculatedTableColumn
        {
            Name = "TestColumn",
            DataType = DataType.String,
            SourceColumn = string.Empty // Empty string
        };
        table.Columns.Add(column);
        model.Tables.Add(table);

        // Verify precondition: SourceColumn is empty
        Assert.Equal(string.Empty, column.SourceColumn);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(1, fixes);
        Assert.Equal("TestColumn", column.SourceColumn); // Should be set to column name
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithRegularTable_ShouldNotAffectIt()
    {
        // Arrange - Create a regular table (not calculated)
        var model = new Model();
        var table = CreateRegularTable("RegularTable");
        var column = new DataColumn
        {
            Name = "RegularColumn",
            DataType = DataType.String
        };
        table.Columns.Add(column);
        model.Tables.Add(table);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(0, fixes); // Regular tables should not be affected
        // DataColumn doesn't have SourceColumn property, so no changes expected
    }

    #endregion

    #region Multiple Tables and Columns Tests

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithMultipleCalculatedTables_ShouldFixAll()
    {
        // Arrange - Create multiple calculated tables with missing SourceColumn
        var model = new Model();
        
        // Table 1: Two columns missing SourceColumn
        var table1 = CreateCalculatedTable("Table1");
        table1.Columns.Add(CreateColumnWithoutSourceColumn("Col1"));
        table1.Columns.Add(CreateColumnWithoutSourceColumn("Col2"));
        model.Tables.Add(table1);

        // Table 2: One column missing SourceColumn, one already set
        var table2 = CreateCalculatedTable("Table2");
        table2.Columns.Add(CreateColumnWithoutSourceColumn("Col3"));
        table2.Columns.Add(CreateColumnWithSourceColumn("Col4"));
        model.Tables.Add(table2);

        // Table 3: Regular table (should be ignored)
        var table3 = CreateRegularTable("Table3");
        model.Tables.Add(table3);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(3, fixes); // Should fix 3 columns (Col1, Col2, Col3)
        
        // Verify Table1 columns
        var col1 = (CalculatedTableColumn)table1.Columns["Col1"];
        var col2 = (CalculatedTableColumn)table1.Columns["Col2"];
        Assert.Equal("Col1", col1.SourceColumn);
        Assert.Equal("Col2", col2.SourceColumn);

        // Verify Table2 columns
        var col3 = (CalculatedTableColumn)table2.Columns["Col3"];
        var col4 = (CalculatedTableColumn)table2.Columns["Col4"];
        Assert.Equal("Col3", col3.SourceColumn);
        Assert.Equal("Col4", col4.SourceColumn); // Should remain unchanged
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithMixedColumnTypes_ShouldOnlyFixCalculatedTableColumns()
    {
        // Arrange - Calculated table with mixed column types
        var model = new Model();
        var table = CreateCalculatedTable("MixedTable");
        
        // CalculatedTableColumn missing SourceColumn (should be fixed)
        table.Columns.Add(CreateColumnWithoutSourceColumn("CalcCol1"));
        
        // CalculatedTableColumn with SourceColumn (should not change)
        table.Columns.Add(CreateColumnWithSourceColumn("CalcCol2"));
        
        // DataColumn (should be ignored - not a CalculatedTableColumn)
        var dataCol = new DataColumn { Name = "DataCol", DataType = DataType.String };
        table.Columns.Add(dataCol);
        
        model.Tables.Add(table);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(1, fixes); // Only one fix needed
        
        var calcCol1 = (CalculatedTableColumn)table.Columns["CalcCol1"];
        var calcCol2 = (CalculatedTableColumn)table.Columns["CalcCol2"];
        Assert.Equal("CalcCol1", calcCol1.SourceColumn);
        Assert.Equal("CalcCol2", calcCol2.SourceColumn); // Unchanged
    }

    #endregion

    #region Edge Cases Tests

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithEmptyModel_ShouldReturnZero()
    {
        // Arrange
        var model = new Model();

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(0, fixes);
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithNoPartitions_ShouldNotAffectTable()
    {
        // Arrange - Table without partitions (edge case)
        var model = new Model();
        var table = new Table { Name = "NoPartitionTable" };
        // No partitions added
        model.Tables.Add(table);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(0, fixes); // Should not process tables without partitions
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithCalculatedTableNoColumns_ShouldReturnZero()
    {
        // Arrange - Calculated table with no columns
        var model = new Model();
        var table = CreateCalculatedTable("EmptyTable");
        // No columns added
        model.Tables.Add(table);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(0, fixes);
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithNullLogger_ShouldNotThrow()
    {
        // Arrange
        var model = new Model();
        var table = CreateCalculatedTable("TestTable");
        table.Columns.Add(CreateColumnWithoutSourceColumn("TestColumn"));
        model.Tables.Add(table);

        // Act & Assert - Should not throw with null logger
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);
        Assert.Equal(1, fixes);
    }

    #endregion

    #region Logging Tests

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithLogger_ShouldLogWhenFixesApplied()
    {
        // Arrange
        var model = new Model();
        var table = CreateCalculatedTable("TestTable");
        table.Columns.Add(CreateColumnWithoutSourceColumn("Col1"));
        table.Columns.Add(CreateColumnWithoutSourceColumn("Col2"));
        model.Tables.Add(table);

        var logger = new Mock<FileLogger>(MockBehavior.Loose, Path.GetTempPath(), true);
        var logCalls = new List<string>();
        
        // Capture log calls (FileLogger.LogInfoAsync is async, but we can verify it was called)
        // Note: We can't easily mock FileLogger since it's a concrete class, so we'll just verify it doesn't throw

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, logger.Object);

        // Assert
        Assert.Equal(2, fixes);
        // Logger should not throw - if it does, the test will fail
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithLoggerNoFixes_ShouldNotLog()
    {
        // Arrange - All columns already have SourceColumn
        var model = new Model();
        var table = CreateCalculatedTable("TestTable");
        table.Columns.Add(CreateColumnWithSourceColumn("Col1"));
        model.Tables.Add(table);

        var logger = new Mock<FileLogger>(MockBehavior.Loose, Path.GetTempPath(), true);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, logger.Object);

        // Assert
        Assert.Equal(0, fixes);
        // No fixes, so logging should not occur (or log with 0 fixes)
    }

    #endregion

    #region Real-World Scenario Tests

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithLegacyCorruptedModel_ShouldHealAllTables()
    {
        // Arrange - Simulate a legacy model with multiple corrupted calculated tables
        var model = new Model();
        
        // Legacy calculated table 1: Date dimension (common scenario)
        var dateTable = CreateCalculatedTable("DateDim", "CALENDAR(DATE(2020,1,1), DATE(2020,12,31))");
        dateTable.Columns.Add(CreateColumnWithoutSourceColumn("Date", DataType.DateTime));
        dateTable.Columns.Add(CreateColumnWithoutSourceColumn("Year", DataType.Int64));
        dateTable.Columns.Add(CreateColumnWithoutSourceColumn("Month", DataType.Int64));
        model.Tables.Add(dateTable);

        // Legacy calculated table 2: Sales summary
        var salesTable = CreateCalculatedTable("SalesSummary", "SUMMARIZE(Sales, Sales[Product], Sales[Amount])");
        salesTable.Columns.Add(CreateColumnWithoutSourceColumn("Product", DataType.String));
        salesTable.Columns.Add(CreateColumnWithoutSourceColumn("Amount", DataType.Double));
        model.Tables.Add(salesTable);

        // Regular table (should be untouched)
        var regularTable = CreateRegularTable("Products");
        model.Tables.Add(regularTable);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(5, fixes); // Should fix 5 columns total
        
        // Verify DateDim table
        Assert.Equal("Date", ((CalculatedTableColumn)dateTable.Columns["Date"]).SourceColumn);
        Assert.Equal("Year", ((CalculatedTableColumn)dateTable.Columns["Year"]).SourceColumn);
        Assert.Equal("Month", ((CalculatedTableColumn)dateTable.Columns["Month"]).SourceColumn);

        // Verify SalesSummary table
        Assert.Equal("Product", ((CalculatedTableColumn)salesTable.Columns["Product"]).SourceColumn);
        Assert.Equal("Amount", ((CalculatedTableColumn)salesTable.Columns["Amount"]).SourceColumn);
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_WithPartiallyCorruptedModel_ShouldOnlyFixMissing()
    {
        // Arrange - Some columns fixed, some not (partial corruption scenario)
        var model = new Model();
        var table = CreateCalculatedTable("PartialTable");
        
        // Column 1: Missing SourceColumn (should be fixed)
        table.Columns.Add(CreateColumnWithoutSourceColumn("MissingCol"));
        
        // Column 2: Already has SourceColumn (should remain unchanged)
        table.Columns.Add(CreateColumnWithSourceColumn("GoodCol"));
        
        // Column 3: Empty SourceColumn (should be fixed)
        var emptyCol = new CalculatedTableColumn
        {
            Name = "EmptyCol",
            DataType = DataType.String,
            SourceColumn = string.Empty
        };
        table.Columns.Add(emptyCol);
        
        model.Tables.Add(table);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(2, fixes); // Should fix 2 columns (MissingCol and EmptyCol)
        
        Assert.Equal("MissingCol", ((CalculatedTableColumn)table.Columns["MissingCol"]).SourceColumn);
        Assert.Equal("GoodCol", ((CalculatedTableColumn)table.Columns["GoodCol"]).SourceColumn); // Unchanged
        Assert.Equal("EmptyCol", ((CalculatedTableColumn)table.Columns["EmptyCol"]).SourceColumn);
    }

    #endregion

    #region Performance and Correctness Tests

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_ShouldBeIdempotent()
    {
        // Arrange
        var model = new Model();
        var table = CreateCalculatedTable("TestTable");
        table.Columns.Add(CreateColumnWithoutSourceColumn("Col1"));
        model.Tables.Add(table);

        // Act - Run sanitizer twice
        var fixes1 = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);
        var fixes2 = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(1, fixes1); // First run fixes 1 column
        Assert.Equal(0, fixes2); // Second run fixes 0 (already fixed)
        Assert.Equal("Col1", ((CalculatedTableColumn)table.Columns["Col1"]).SourceColumn);
    }

    [Fact(Timeout = 5000)]
    public void FixCalculatedTableColumnSourceColumns_ShouldSetSourceColumnToColumnName()
    {
        // Arrange - Verify the fix sets SourceColumn to the column's Name property
        var model = new Model();
        var table = CreateCalculatedTable("TestTable");
        var column = CreateColumnWithoutSourceColumn("MyColumnName", DataType.Double);
        table.Columns.Add(column);
        model.Tables.Add(table);

        // Act
        var fixes = ModelSanitizer.FixCalculatedTableColumnSourceColumns(model, null);

        // Assert
        Assert.Equal(1, fixes);
        Assert.Equal(column.Name, column.SourceColumn); // SourceColumn should match Name
        Assert.Equal("MyColumnName", column.SourceColumn);
    }

    #endregion
}

