using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Unified Table/DAX Expression Generator
/// Centralizes all DAX table expression generation logic to ensure consistency
/// and prevent DATATABLE constant expression errors.
/// 
/// PRODUCTION-GRADE: Enforces rules:
/// 1. DATATABLE only when rowCount small AND no dynamic expressions
/// 2. Groups/Random require ADDCOLUMNS/CROSSJOIN logic
/// 3. NEVER include EVALUATE keyword
/// 4. Generate expression BEFORE creating TOM table
/// </summary>
public class TableExpressionGenerator
{
    private const int DataTableThreshold = 20; // DATATABLE only for <= 20 rows

    /// <summary>
    /// Generates the appropriate DAX expression for table creation
    /// Automatically selects DATATABLE or CALENDAR/ADDCOLUMNS based on requirements
    /// </summary>
    public string GenerateTableExpression(
        List<DataTableColumn> columns,
        int rowCount,
        bool useRandomValues = false,
        Dictionary<string, object>? groups = null)
    {
        // Rule 1: DATATABLE only when rowCount small AND no dynamic expressions
        bool canUseDataTable = rowCount <= DataTableThreshold && 
                               !useRandomValues && 
                               groups == null;

        if (canUseDataTable)
        {
            return GenerateDataTableExpression(columns, rowCount);
        }
        else
        {
            // Rule 2: Groups/Random require ADDCOLUMNS/CROSSJOIN logic
            return GenerateCalendarExpression(columns, rowCount, useRandomValues, groups);
        }
    }

    /// <summary>
    /// Generates DATATABLE expression for small static sets
    /// Use ONLY when rowCount <= 20 AND no groups/random values
    /// DATATABLE requires literal constants - no dynamic expressions allowed
    /// </summary>
    public string GenerateDataTableExpression(
        List<DataTableColumn> columns,
        int rowCount)
    {
        if (rowCount > DataTableThreshold)
        {
            throw new InvalidOperationException(
                $"DATATABLE cannot be used for {rowCount} rows (max {DataTableThreshold}). " +
                "Use GenerateCalendarExpression for larger tables.");
        }

        var sb = new StringBuilder();
        sb.Append("DATATABLE(");  // Rule 3: NEVER include EVALUATE keyword

        // Build column definitions: "Column1", INTEGER, "Column2", STRING, ...
        var colDefs = new List<string>();
        foreach (var col in columns)
        {
            colDefs.Add($"\"{col.Name}\"");
            colDefs.Add(MapDataTypeToDaxType(col.DataType));
        }
        sb.Append(string.Join(", ", colDefs));
        sb.Append(", ");

        // Build row data - DATATABLE requires literal values or unquoted DATE() expressions
        sb.Append("{");
        var rows = new List<string>();

        for (int i = 0; i < rowCount; i++)
        {
            var rowValues = new List<string>();
            foreach (var col in columns)
            {
                // DATATABLE requires constants - use static default values
                var value = GetDefaultValueForDataTable(col.DataType, i);
                rowValues.Add(FormatValueForDataTable(value, col.DataType));
            }
            rows.Add("{" + string.Join(", ", rowValues) + "}");
        }

        sb.Append(string.Join(", ", rows));
        sb.Append("}");

        sb.Append(")");
        return sb.ToString();
    }

    /// <summary>
    /// Generates CALENDAR + ADDCOLUMNS expression for larger/dynamic sets
    /// Use for rowCount > 20, random values, or time-series data
    /// Supports groups and random values via dynamic expressions
    /// </summary>
    public string GenerateCalendarExpression(
        List<DataTableColumn> columns,
        int rowCount,
        bool useRandomValues = false,
        Dictionary<string, object>? groups = null)
    {
        var sb = new StringBuilder();

        // Determine date range for CALENDAR
        var startDate = $"TODAY() - {rowCount - 1}";
        var endDate = "TODAY()";

        // Start with CALENDAR to generate date rows
        sb.Append("ADDCOLUMNS(");
        sb.Append($"CALENDAR({startDate}, {endDate}),");

        // Add columns using ADDCOLUMNS
        var columnExpressions = new List<string>();

        // Handle first column if it's DATE/DATETIME type
        // CALENDAR already provides a [Date] column, so we need to handle this carefully
        if (columns.Count > 0 && (columns[0].DataType == "DATE" || columns[0].DataType == "DATETIME"))
        {
            // Only add the column if the name is NOT "Date" (to avoid duplicate)
            // If name is "Date", CALENDAR already provides it, so skip adding it
            if (!string.Equals(columns[0].Name, "Date", StringComparison.OrdinalIgnoreCase))
            {
                // Map the custom-named DATE column to CALENDAR's [Date] column
                columnExpressions.Add($"\"{columns[0].Name}\", [Date]");
            }
            // If name is "Date", skip it - CALENDAR already provides it
        }
        else if (columns.Count > 0)
        {
            // First column is not DATE/DATETIME, process it normally
            var col = columns[0];
            var expression = GenerateColumnExpression(col, useRandomValues, groups, "Date");
            columnExpressions.Add($"\"{col.Name}\", {expression}");
        }

        // Generate expressions for remaining columns
        for (int i = 1; i < columns.Count; i++)
        {
            var col = columns[i];
            var expression = GenerateColumnExpression(col, useRandomValues, groups, "Date");
            columnExpressions.Add($"\"{col.Name}\", {expression}");
        }

        sb.Append(string.Join(", ", columnExpressions));
        sb.Append(")");

        return sb.ToString();
    }

    /// <summary>
    /// Generates a column expression for ADDCOLUMNS
    /// Handles groups, random values, and default values
    /// </summary>
    private string GenerateColumnExpression(
        DataTableColumn col,
        bool useRandomValues,
        Dictionary<string, object>? groups,
        string rowIndexColumn = "Date")
    {
        // Check if this column is in groups
        if (groups != null && groups.ContainsKey(col.Name))
        {
            var groupValues = groups[col.Name];
            if (groupValues is List<object> groupList && groupList.Count > 0)
            {
                // Cycle through group values using SWITCH
                var groupExpr = new StringBuilder();
                groupExpr.Append("SWITCH(");
                groupExpr.Append($"MOD(DATEDIFF([{rowIndexColumn}], TODAY(), DAY), {groupList.Count}),");
                
                for (int i = 0; i < groupList.Count; i++)
                {
                    var groupValue = FormatValueForDaxExpression(groupList[i], col.DataType);
                    groupExpr.Append($"{i}, {groupValue},");
                }
                
                // Default to first value
                var firstValue = FormatValueForDaxExpression(groupList[0], col.DataType);
                groupExpr.Append($"{firstValue}");
                groupExpr.Append(")");
                
                return groupExpr.ToString();
            }
            else
            {
                return FormatValueForDaxExpression(groupValues, col.DataType);
            }
        }
        else if (useRandomValues)
        {
            return GenerateRandomValueExpression(col.DataType);
        }
        else
        {
            return GenerateDefaultValueExpression(col.DataType, rowIndexColumn);
        }
    }

    /// <summary>
    /// Generates random value expression based on data type
    /// </summary>
    private string GenerateRandomValueExpression(string dataType)
    {
        return dataType.ToUpperInvariant() switch
        {
            "INTEGER" or "INT64" => "INT(RAND() * 1000) + 1",
            "DOUBLE" or "DECIMAL" => "RAND() * 1000",
            "STRING" or "TEXT" => "\"Value\" & FORMAT(INT(RAND() * 1000), \"0\")",
            "BOOLEAN" or "BOOL" => "IF(RAND() > 0.5, TRUE(), FALSE())",
            "DATETIME" or "DATE" => "TODAY() - INT(RAND() * 365)",
            "CURRENCY" => "RAND() * 1000",
            _ => "INT(RAND() * 1000) + 1"
        };
    }

    /// <summary>
    /// Generates default value expression based on data type
    /// </summary>
    private string GenerateDefaultValueExpression(string dataType, string rowIndexColumn)
    {
        return dataType.ToUpperInvariant() switch
        {
            "INTEGER" or "INT64" => $"DATEDIFF([{rowIndexColumn}], TODAY(), DAY)",
            "DOUBLE" or "DECIMAL" => $"DATEDIFF([{rowIndexColumn}], TODAY(), DAY) * 1.0",
            "STRING" or "TEXT" => $"\"Row\" & FORMAT(DATEDIFF([{rowIndexColumn}], TODAY(), DAY), \"0\")",
            "BOOLEAN" or "BOOL" => $"IF(MOD(DATEDIFF([{rowIndexColumn}], TODAY(), DAY), 2) = 0, TRUE(), FALSE())",
            "DATETIME" or "DATE" => $"[{rowIndexColumn}]",
            "CURRENCY" => $"DATEDIFF([{rowIndexColumn}], TODAY(), DAY) * 1.0",
            _ => $"DATEDIFF([{rowIndexColumn}], TODAY(), DAY)"
        };
    }

    /// <summary>
    /// Gets default value for DATATABLE (must be constant)
    /// </summary>
    private object GetDefaultValueForDataTable(string dataType, int index)
    {
        return dataType.ToUpperInvariant() switch
        {
            "INTEGER" or "INT64" => index + 1,
            "DOUBLE" or "DECIMAL" => (index + 1) * 1.0,
            "STRING" or "TEXT" => $"Row{index + 1}",
            "BOOLEAN" or "BOOL" => index % 2 == 0,
            "DATETIME" or "DATE" => DateTime.Today.AddDays(-index),
            "CURRENCY" => (index + 1) * 1.0m,
            _ => index + 1
        };
    }

    /// <summary>
    /// Formats value for DATATABLE (literal constants only)
    /// </summary>
    private string FormatValueForDataTable(object value, string dataType)
    {
        return dataType.ToUpperInvariant() switch
        {
            "STRING" or "TEXT" => $"\"{value}\"",
            "BOOLEAN" or "BOOL" => value.ToString()!.ToUpperInvariant(),
            "DATETIME" or "DATE" when value is DateTime dt => $"DATE({dt.Year}, {dt.Month}, {dt.Day})",
            _ => value.ToString() ?? "0"
        };
    }

    /// <summary>
    /// Formats value for DAX expression (supports dynamic expressions)
    /// </summary>
    private string FormatValueForDaxExpression(object value, string dataType)
    {
        return dataType.ToUpperInvariant() switch
        {
            "STRING" or "TEXT" => $"\"{value}\"",
            "BOOLEAN" or "BOOL" => value.ToString()!.ToUpperInvariant(),
            "DATETIME" or "DATE" when value is DateTime dt => $"DATE({dt.Year}, {dt.Month}, {dt.Day})",
            _ => value.ToString() ?? "0"
        };
    }

    /// <summary>
    /// Maps data type to DAX type name for DATATABLE
    /// </summary>
    private string MapDataTypeToDaxType(string dataType)
    {
        return dataType.ToUpperInvariant() switch
        {
            "INTEGER" or "INT64" => "INTEGER",
            "DOUBLE" or "DECIMAL" => "DOUBLE",
            "STRING" or "TEXT" => "STRING",
            "BOOLEAN" or "BOOL" => "BOOLEAN",
            "DATETIME" or "DATE" => "DATETIME",
            "CURRENCY" => "CURRENCY",
            _ => "INTEGER"
        };
    }
}

/// <summary>
/// Data table column definition
/// </summary>
public class DataTableColumn
{
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Expression { get; set; }
}






