using System;
using System.Collections.Generic;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

/// <summary>
/// Comprehensive unit tests for TableExpressionGenerator
/// Tests the unified DAX table expression generation logic
/// </summary>
public class TableExpressionGeneratorTests
{
    #region Helper Methods

    private List<DataTableColumn> CreateColumns(params (string name, string dataType)[] columns)
    {
        var result = new List<DataTableColumn>();
        foreach (var (name, dataType) in columns)
        {
            result.Add(new DataTableColumn { Name = name, DataType = dataType });
        }
        return result;
    }

    #endregion

    #region GenerateTableExpression - Automatic Selection Tests

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_SmallStaticSet_ShouldUseDataTable()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"), ("Name", "STRING"));
        int rowCount = 10; // Small set
        bool useRandomValues = false;
        Dictionary<string, object>? groups = null;

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, useRandomValues, groups);

        // Assert
        Assert.StartsWith("DATATABLE(", expression);
        Assert.DoesNotContain("EVALUATE", expression);
        Assert.DoesNotContain("CALENDAR", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_LargeSet_ShouldUseCalendar()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("Date", "DATE"), ("Value", "DOUBLE"));
        int rowCount = 365; // Large set
        bool useRandomValues = false;
        Dictionary<string, object>? groups = null;

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, useRandomValues, groups);

        // Assert
        Assert.Contains("CALENDAR", expression);
        Assert.Contains("ADDCOLUMNS", expression);
        Assert.DoesNotContain("EVALUATE", expression);
        Assert.DoesNotContain("DATATABLE", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_WithRandomValues_ShouldUseCalendar()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"), ("Value", "DOUBLE"));
        int rowCount = 10; // Small but has random values
        bool useRandomValues = true;
        Dictionary<string, object>? groups = null;

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, useRandomValues, groups);

        // Assert
        Assert.Contains("CALENDAR", expression);
        Assert.Contains("RAND", expression);
        Assert.DoesNotContain("DATATABLE", expression); // DATATABLE can't use RAND
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_WithGroups_ShouldUseCalendar()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("Date", "DATE"), ("Group", "STRING"));
        int rowCount = 10;
        bool useRandomValues = false;
        var groups = new Dictionary<string, object>
        {
            { "Group", new List<object> { "Group A", "Group B", "Group C" } }
        };

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, useRandomValues, groups);

        // Assert
        Assert.Contains("CALENDAR", expression);
        Assert.Contains("SWITCH", expression); // Groups use SWITCH
        Assert.DoesNotContain("DATATABLE", expression); // DATATABLE can't use groups
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_ShouldNeverIncludeEvaluate()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"));
        
        // Act - Test both paths
        var dataTableExpr = generator.GenerateTableExpression(columns, 10, false, null);
        var calendarExpr = generator.GenerateTableExpression(columns, 100, false, null);

        // Assert
        Assert.DoesNotContain("EVALUATE", dataTableExpr);
        Assert.DoesNotContain("EVALUATE", calendarExpr);
    }

    #endregion

    #region GenerateDataTableExpression Tests

    [Fact(Timeout = 5000)]
    public void GenerateDataTableExpression_ShouldCreateValidDataTableSyntax()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(
            ("ID", "INTEGER"),
            ("Name", "STRING"),
            ("Amount", "DOUBLE")
        );
        int rowCount = 5;

        // Act
        var expression = generator.GenerateDataTableExpression(columns, rowCount);

        // Assert
        Assert.StartsWith("DATATABLE(", expression);
        Assert.Contains("\"ID\"", expression);
        Assert.Contains("\"Name\"", expression);
        Assert.Contains("\"Amount\"", expression);
        Assert.Contains("INTEGER", expression);
        Assert.Contains("STRING", expression);
        Assert.Contains("DOUBLE", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateDataTableExpression_ShouldGenerateCorrectRowCount()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"));
        int rowCount = 3;

        // Act
        var expression = generator.GenerateDataTableExpression(columns, rowCount);

        // Assert
        // Format: DATATABLE("ID", INTEGER, { {1}, {2}, {3} })
        // Verify the expression contains the expected number of row values
        // Each row value appears as a number (1, 2, 3) in the expression
        // Count occurrences of row values by checking for the pattern
        Assert.Contains("{1}", expression);
        Assert.Contains("{2}", expression);
        Assert.Contains("{3}", expression);
        // Verify it doesn't contain a 4th row
        Assert.DoesNotContain("{4}", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateDataTableExpression_WithLargeRowCount_ShouldThrow()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"));
        int rowCount = 25; // Exceeds threshold

        // Act & Assert
        Assert.Throws<InvalidOperationException>(() =>
            generator.GenerateDataTableExpression(columns, rowCount));
    }

    [Fact(Timeout = 5000)]
    public void GenerateDataTableExpression_ShouldFormatValuesCorrectly()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(
            ("ID", "INTEGER"),
            ("Name", "STRING"),
            ("IsActive", "BOOLEAN")
        );
        int rowCount = 2;

        // Act
        var expression = generator.GenerateDataTableExpression(columns, rowCount);

        // Assert
        // INTEGER values should not be quoted
        Assert.Contains("1", expression);
        Assert.Contains("2", expression);
        // STRING values should be quoted
        Assert.Contains("\"Row", expression);
        // BOOLEAN values should be uppercase
        Assert.Contains("TRUE", expression);
        Assert.Contains("FALSE", expression);
    }

    #endregion

    #region GenerateCalendarExpression Tests

    [Fact(Timeout = 5000)]
    public void GenerateCalendarExpression_ShouldCreateValidCalendarSyntax()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("Date", "DATE"), ("Value", "DOUBLE"));
        int rowCount = 100;

        // Act
        var expression = generator.GenerateCalendarExpression(columns, rowCount, false, null);

        // Assert
        Assert.Contains("ADDCOLUMNS", expression);
        Assert.Contains("CALENDAR", expression);
        Assert.Contains("TODAY()", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateCalendarExpression_WithRandomValues_ShouldIncludeRand()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"), ("Value", "DOUBLE"));
        int rowCount = 50;
        bool useRandomValues = true;

        // Act
        var expression = generator.GenerateCalendarExpression(columns, rowCount, useRandomValues, null);

        // Assert
        Assert.Contains("RAND()", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateCalendarExpression_WithGroups_ShouldIncludeSwitch()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("Date", "DATE"), ("Group", "STRING"));
        int rowCount = 30;
        var groups = new Dictionary<string, object>
        {
            { "Group", new List<object> { "A", "B", "C" } }
        };

        // Act
        var expression = generator.GenerateCalendarExpression(columns, rowCount, false, groups);

        // Assert
        Assert.Contains("SWITCH", expression);
        Assert.Contains("MOD", expression);
        Assert.Contains("\"A\"", expression);
        Assert.Contains("\"B\"", expression);
        Assert.Contains("\"C\"", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateCalendarExpression_ShouldCalculateDateRange()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("Date", "DATE"));
        int rowCount = 365;

        // Act
        var expression = generator.GenerateCalendarExpression(columns, rowCount, false, null);

        // Assert
        // Should calculate: TODAY() - (rowCount - 1) to TODAY()
        Assert.Contains("TODAY() - 364", expression); // rowCount - 1
        Assert.Contains("TODAY()", expression);
    }

    #endregion

    #region Data Type Mapping Tests

    [Theory(Timeout = 5000)]
    [InlineData("INTEGER", "INTEGER")]
    [InlineData("INT64", "INTEGER")]
    [InlineData("DOUBLE", "DOUBLE")]
    [InlineData("DECIMAL", "DOUBLE")]
    [InlineData("STRING", "STRING")]
    [InlineData("TEXT", "STRING")]
    [InlineData("BOOLEAN", "BOOLEAN")]
    [InlineData("BOOL", "BOOLEAN")]
    [InlineData("DATETIME", "DATETIME")]
    [InlineData("DATE", "DATETIME")]
    [InlineData("CURRENCY", "CURRENCY")]
    public void GenerateDataTableExpression_ShouldMapDataTypesCorrectly(string inputType, string expectedDaxType)
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("TestCol", inputType));
        int rowCount = 1;

        // Act
        var expression = generator.GenerateDataTableExpression(columns, rowCount);

        // Assert
        Assert.Contains(expectedDaxType, expression);
    }

    #endregion

    #region Edge Cases Tests

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_WithZeroRows_ShouldHandleGracefully()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"));
        int rowCount = 0;

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, false, null);

        // Assert
        Assert.NotNull(expression);
        // Should use DATATABLE for 0 rows (small set)
        Assert.StartsWith("DATATABLE(", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_WithExactlyThresholdRows_ShouldUseDataTable()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"));
        int rowCount = 20; // Exactly at threshold

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, false, null);

        // Assert
        Assert.StartsWith("DATATABLE(", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_WithOneMoreThanThreshold_ShouldUseCalendar()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("ID", "INTEGER"));
        int rowCount = 21; // One more than threshold

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, false, null);

        // Assert
        Assert.Contains("CALENDAR", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_WithMultipleGroups_ShouldHandleAll()
    {
        // Arrange
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(("Date", "DATE"), ("Category", "STRING"), ("Region", "STRING"));
        var groups = new Dictionary<string, object>
        {
            { "Category", new List<object> { "A", "B" } },
            { "Region", new List<object> { "North", "South" } }
        };

        // Act
        var expression = generator.GenerateTableExpression(columns, 50, false, groups);

        // Assert
        Assert.Contains("SWITCH", expression);
        Assert.Contains("\"Category\"", expression);
        Assert.Contains("\"Region\"", expression);
    }

    #endregion

    #region Real-World Scenario Tests

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_DateDimension_ShouldUseCalendar()
    {
        // Arrange - Date dimension table (common scenario)
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(
            ("Date", "DATE"),
            ("Year", "INTEGER"),
            ("Month", "INTEGER"),
            ("MonthName", "STRING"),
            ("Quarter", "INTEGER")
        );
        int rowCount = 1095; // 3 years of dates

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, false, null);

        // Assert
        Assert.Contains("CALENDAR", expression);
        Assert.Contains("ADDCOLUMNS", expression);
        // Note: "Date" column is NOT added via ADDCOLUMNS because CALENDAR already provides it
        // This prevents duplicate column error: "Function 'ADDCOLUMNS' cannot add column [Date] since it already exists."
        Assert.DoesNotContain("\"Date\"", expression); // Should NOT add "Date" via ADDCOLUMNS
        Assert.Contains("\"Year\"", expression); // Other columns should still be added
        Assert.Contains("\"Month\"", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_LookupTable_ShouldUseDataTable()
    {
        // Arrange - Small lookup table (common scenario)
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(
            ("Code", "STRING"),
            ("Description", "STRING")
        );
        int rowCount = 10; // Small lookup table

        // Act
        var expression = generator.GenerateTableExpression(columns, rowCount, false, null);

        // Assert
        Assert.StartsWith("DATATABLE(", expression);
    }

    [Fact(Timeout = 5000)]
    public void GenerateTableExpression_TimeSeriesWithGroups_ShouldUseCalendar()
    {
        // Arrange - Time series with groups (common scenario)
        var generator = new TableExpressionGenerator();
        var columns = CreateColumns(
            ("Date", "DATE"),
            ("Group", "STRING"),
            ("Value", "DOUBLE")
        );
        var groups = new Dictionary<string, object>
        {
            { "Group", new List<object> { "Group A", "Group B", "Group C", "Group D" } }
        };

        // Act
        var expression = generator.GenerateTableExpression(columns, 365, true, groups);

        // Assert
        Assert.Contains("CALENDAR", expression);
        Assert.Contains("SWITCH", expression); // Groups
        Assert.Contains("RAND", expression); // Random values
    }

    #endregion
}

