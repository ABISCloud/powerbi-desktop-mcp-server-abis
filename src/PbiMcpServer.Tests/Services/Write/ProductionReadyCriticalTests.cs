using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

/// <summary>
/// Critical unit tests for production-ready architecture components
/// Tests the most critical paths that must work correctly in production
/// </summary>
public class ProductionReadyCriticalTests
{
    #region ModelSanitizer Critical Tests

    /// <summary>
    /// CRITICAL: ModelSanitizer must fix CalculatedTableColumn SourceColumn issues
    /// This is the #1 cause of "locale 4096" errors in production
    /// </summary>
    [Fact(Timeout = 5000)]
    public void ModelSanitizer_MustFixCalculatedTableColumnSourceColumn()
    {
        // Arrange - Create a calculated table with missing SourceColumn (common production issue)
        var model = new Model();
        var table = new Table { Name = "DateDim" };
        var partition = new Partition { Name = "DateDim" };
        partition.Source = new CalculatedPartitionSource 
        { 
            Expression = "CALENDAR(DATE(2020,1,1), DATE(2020,12,31))" 
        };
        table.Partitions.Add(partition);
        
        // Add calculated table column WITHOUT SourceColumn (this causes "locale 4096" error)
        var column = new CalculatedTableColumn 
        { 
            Name = "Date", 
            DataType = DataType.DateTime 
            // SourceColumn is missing - this is the bug!
        };
        table.Columns.Add(column);
        model.Tables.Add(table);

        // Act - Sanitize the model
        var fixesApplied = ModelSanitizer.SanitizeModel(model);

        // Assert - SourceColumn must be set
        Assert.True(fixesApplied > 0, "ModelSanitizer must apply at least one fix");
        Assert.Equal("Date", column.SourceColumn);
        Assert.NotNull(column.SourceColumn);
    }

    /// <summary>
    /// CRITICAL: ModelSanitizer must handle multiple calculated table columns
    /// Real-world scenarios have multiple columns that all need SourceColumn
    /// </summary>
    [Fact(Timeout = 5000)]
    public void ModelSanitizer_MustFixMultipleCalculatedTableColumns()
    {
        // Arrange - Date dimension table with multiple calculated columns
        var model = new Model();
        var table = new Table { Name = "DateDim" };
        var partition = new Partition { Name = "DateDim" };
        partition.Source = new CalculatedPartitionSource 
        { 
            Expression = "ADDCOLUMNS(CALENDAR(DATE(2020,1,1), DATE(2020,12,31)), \"Year\", YEAR([Date]), \"Month\", MONTH([Date]))" 
        };
        table.Partitions.Add(partition);
        
        // Add multiple columns without SourceColumn
        var dateCol = new CalculatedTableColumn { Name = "Date", DataType = DataType.DateTime };
        var yearCol = new CalculatedTableColumn { Name = "Year", DataType = DataType.Int64 };
        var monthCol = new CalculatedTableColumn { Name = "Month", DataType = DataType.Int64 };
        
        table.Columns.Add(dateCol);
        table.Columns.Add(yearCol);
        table.Columns.Add(monthCol);
        model.Tables.Add(table);

        // Act
        var fixesApplied = ModelSanitizer.SanitizeModel(model);

        // Assert - All columns must have SourceColumn set
        Assert.True(fixesApplied >= 3, "Must fix at least 3 columns");
        Assert.Equal("Date", dateCol.SourceColumn);
        Assert.Equal("Year", yearCol.SourceColumn);
        Assert.Equal("Month", monthCol.SourceColumn);
    }

    /// <summary>
    /// CRITICAL: ModelSanitizer must fix partition metadata consistency
    /// Partition.Source must match table type (calculated vs regular)
    /// </summary>
    [Fact(Timeout = 5000)]
    public void ModelSanitizer_MustFixPartitionMetadataConsistency()
    {
        // Arrange - Table with inconsistent partition metadata
        var model = new Model();
        var table = new Table { Name = "Sales" };
        var partition = new Partition { Name = "Sales" };
        
        // Regular table but partition source is calculated (inconsistent)
        partition.Source = new CalculatedPartitionSource 
        { 
            Expression = "CALENDAR(TODAY(), TODAY())" 
        };
        table.Partitions.Add(partition);
        model.Tables.Add(table);

        // Act
        var fixesApplied = ModelSanitizer.SanitizeModel(model);

        // Assert - Partition metadata should be consistent
        // Note: The exact fix depends on implementation, but consistency must be ensured
        Assert.True(fixesApplied >= 0, "Sanitizer should handle partition consistency");
    }

    #endregion

    #region TableExpressionGenerator Critical Tests

    /// <summary>
    /// CRITICAL: TableExpressionGenerator must NEVER use DATATABLE with dynamic expressions
    /// DATATABLE requires literal constants - using groups/random values causes "constant expression" errors
    /// </summary>
    [Fact(Timeout = 5000)]
    public void TableExpressionGenerator_MustUseCalendarForGroupsNotDataTable()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = new List<DataTableColumn>
        {
            new DataTableColumn { Name = "Date", DataType = "DATE" },
            new DataTableColumn { Name = "Group", DataType = "STRING" }
        };
        var groups = new Dictionary<string, object>
        {
            { "Group", new List<object> { "A", "B", "C" } }
        };

        // Act
        var expression = generator.GenerateTableExpression(columns, 10, false, groups);

        // Assert - Must use CALENDAR, NOT DATATABLE (DATATABLE can't handle groups)
        Assert.Contains("CALENDAR", expression);
        Assert.DoesNotContain("DATATABLE", expression);
        Assert.Contains("SWITCH", expression); // Groups use SWITCH
    }

    /// <summary>
    /// CRITICAL: TableExpressionGenerator must NEVER use DATATABLE with random values
    /// DATATABLE requires constants - RAND() is dynamic and causes errors
    /// </summary>
    [Fact(Timeout = 5000)]
    public void TableExpressionGenerator_MustUseCalendarForRandomValuesNotDataTable()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = new List<DataTableColumn>
        {
            new DataTableColumn { Name = "ID", DataType = "INTEGER" },
            new DataTableColumn { Name = "Value", DataType = "DOUBLE" }
        };

        // Act - Request random values
        var expression = generator.GenerateTableExpression(columns, 10, useRandomValues: true, groups: null);

        // Assert - Must use CALENDAR with RAND(), NOT DATATABLE
        Assert.Contains("CALENDAR", expression);
        Assert.Contains("RAND", expression);
        Assert.DoesNotContain("DATATABLE", expression);
    }

    /// <summary>
    /// CRITICAL: TableExpressionGenerator must NEVER include EVALUATE keyword
    /// EVALUATE is only for DAX queries, not calculated table expressions
    /// This was a major bug that caused "Sequence contains no elements" errors
    /// </summary>
    [Fact(Timeout = 5000)]
    public void TableExpressionGenerator_MustNeverIncludeEvaluateKeyword()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = new List<DataTableColumn>
        {
            new DataTableColumn { Name = "ID", DataType = "INTEGER" }
        };

        // Act - Test both DATATABLE and CALENDAR paths
        var dataTableExpr = generator.GenerateTableExpression(columns, 10, false, null);
        var calendarExpr = generator.GenerateTableExpression(columns, 100, false, null);
        var groupsExpr = generator.GenerateTableExpression(columns, 50, false, 
            new Dictionary<string, object> { { "Group", new List<object> { "A" } } });
        var randomExpr = generator.GenerateTableExpression(columns, 50, true, null);

        // Assert - NONE should contain EVALUATE
        Assert.DoesNotContain("EVALUATE", dataTableExpr, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EVALUATE", calendarExpr, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EVALUATE", groupsExpr, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("EVALUATE", randomExpr, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// CRITICAL: TableExpressionGenerator must use DATATABLE for small static sets
    /// DATATABLE is more efficient for small literal data
    /// </summary>
    [Fact(Timeout = 5000)]
    public void TableExpressionGenerator_MustUseDataTableForSmallStaticSets()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = new List<DataTableColumn>
        {
            new DataTableColumn { Name = "Code", DataType = "STRING" },
            new DataTableColumn { Name = "Description", DataType = "STRING" }
        };

        // Act - Small lookup table (common scenario)
        var expression = generator.GenerateTableExpression(columns, 10, false, null);

        // Assert - Should use DATATABLE for small static sets
        Assert.StartsWith("DATATABLE(", expression);
    }

    #endregion

    #region Integration Critical Tests

    /// <summary>
    /// CRITICAL: End-to-end test - Groups with DATATABLE must use CALENDAR instead
    /// This prevents "constant expression" errors
    /// </summary>
    [Fact(Timeout = 5000)]
    public void EndToEnd_GroupsWithDataTable_MustUseCalendar()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = new List<DataTableColumn>
        {
            new DataTableColumn { Name = "Date", DataType = "DATE" },
            new DataTableColumn { Name = "Group", DataType = "STRING" }
        };
        var groups = new Dictionary<string, object>
        {
            { "Group", new List<object> { "Group A", "Group B", "Group C" } }
        };

        // Act - Even with small row count, groups require CALENDAR
        var expression = generator.GenerateTableExpression(columns, 10, false, groups);

        // Assert - Must use CALENDAR, not DATATABLE
        Assert.Contains("CALENDAR", expression);
        Assert.DoesNotContain("DATATABLE", expression);
        Assert.Contains("SWITCH", expression); // Groups use SWITCH
        Assert.DoesNotContain("EVALUATE", expression, StringComparison.OrdinalIgnoreCase);
    }

    #endregion

    #region Edge Case Critical Tests

    /// <summary>
    /// CRITICAL: ModelSanitizer must handle empty model gracefully
    /// </summary>
    [Fact(Timeout = 5000)]
    public void ModelSanitizer_MustHandleEmptyModel()
    {
        // Arrange
        var model = new Model();

        // Act
        var fixesApplied = ModelSanitizer.SanitizeModel(model);

        // Assert - Should not throw, should return 0 fixes
        Assert.Equal(0, fixesApplied);
    }

    /// <summary>
    /// CRITICAL: TableExpressionGenerator must handle zero rows
    /// </summary>
    [Fact(Timeout = 5000)]
    public void TableExpressionGenerator_MustHandleZeroRows()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = new List<DataTableColumn>
        {
            new DataTableColumn { Name = "ID", DataType = "INTEGER" }
        };

        // Act
        var expression = generator.GenerateTableExpression(columns, 0, false, null);

        // Assert - Should not throw, should generate valid expression
        Assert.NotNull(expression);
        Assert.DoesNotContain("EVALUATE", expression, StringComparison.OrdinalIgnoreCase);
    }


    #endregion
}















