using System.Text;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Generates Power Query M expressions for test data tables.
/// Provides better compatibility than DATATABLE for complex test data, especially when CURRENCY type is needed.
/// 
/// LAYER 4: MAXIM Pattern for Test Data
/// For the DAX Validation Test Suite, use Power Query M instead of DATATABLE for complex test data.
/// </summary>
public class PowerQueryMTestDataGenerator
{
    /// <summary>
    /// Generates a Power Query M expression for a test data table.
    /// This is an alternative to DATATABLE that provides better type handling and compatibility.
    /// </summary>
    /// <param name="tableName">Name of the table (used in description)</param>
    /// <param name="columns">Column definitions with name and data type</param>
    /// <param name="rows">Data rows as object arrays (elements can be null)</param>
    /// <param name="description">Optional table description</param>
    /// <returns>Power Query M expression string</returns>
    public string GenerateMTestTable(
        string tableName,
        List<TestDataColumn> columns,
        List<object?[]> rows,
        string? description = null)
    {
        if (columns == null || columns.Count == 0)
            throw new ArgumentException("At least one column is required", nameof(columns));
        
        if (rows == null)
            throw new ArgumentNullException(nameof(rows));

        var sb = new StringBuilder();
        
        // Add description if provided
        if (!string.IsNullOrWhiteSpace(description))
        {
            sb.AppendLine($"[ Description = \"{description}\" ]");
        }
        
        sb.AppendLine($"shared {tableName} = let");
        sb.AppendLine("    Source = #table(");
        
        // Column names
        sb.Append("        {");
        for (int i = 0; i < columns.Count; i++)
        {
            if (i > 0) sb.Append(", ");
            sb.Append($"\"{columns[i].Name}\"");
        }
        sb.AppendLine("},");
        
        // Data rows
        sb.Append("        {");
        for (int i = 0; i < rows.Count; i++)
        {
            if (i > 0) sb.AppendLine(",");
            sb.Append("            {");
            var row = rows[i];
            for (int j = 0; j < row.Length && j < columns.Count; j++)
            {
                if (j > 0) sb.Append(", ");
                sb.Append(FormatMValue(row[j], columns[j].DataType));
            }
            sb.Append("}");
        }
        sb.AppendLine();
        sb.AppendLine("        }");
        sb.AppendLine("    ),");
        
        // Type transformation
        sb.AppendLine("    Typed = Table.TransformColumnTypes(");
        sb.AppendLine("        Source,");
        sb.Append("        {");
        for (int i = 0; i < columns.Count; i++)
        {
            if (i > 0) sb.AppendLine(",");
            sb.Append($"            {{\"{columns[i].Name}\", {MapToMType(columns[i].DataType)}}}");
        }
        sb.AppendLine();
        sb.AppendLine("        }");
        sb.AppendLine("    )");
        sb.AppendLine("in");
        sb.AppendLine("    Typed;");
        
        return sb.ToString();
    }

    /// <summary>
    /// Generates a simple Power Query M expression for a small test table.
    /// </summary>
    public string GenerateSimpleMTable(
        string tableName,
        Dictionary<string, string> columnTypes,
        List<Dictionary<string, object>> rows,
        string? description = null)
    {
        var columns = columnTypes.Select(kvp => new TestDataColumn 
        { 
            Name = kvp.Key, 
            DataType = kvp.Value 
        }).ToList();
        
        var rowArrays = rows.Select(row => 
            columns.Select(col => row.ContainsKey(col.Name) ? row[col.Name] : null).ToArray()
        ).ToList();
        
        return GenerateMTestTable(tableName, columns, rowArrays, description);
    }

    /// <summary>
    /// Formats a value for use in Power Query M expression.
    /// </summary>
    private string FormatMValue(object? value, string dataType)
    {
        if (value == null)
            return "null";
        
        return dataType.ToUpperInvariant() switch
        {
            "STRING" or "TEXT" => $"\"{EscapeString(value.ToString()!)}\"",
            "INTEGER" or "INT64" => value.ToString()!,
            "DOUBLE" or "DECIMAL" or "CURRENCY" => value.ToString()!,
            "BOOLEAN" or "BOOL" => value.ToString()!.ToLowerInvariant(),
            "DATETIME" => FormatMDateTime(value),
            "DATE" => FormatMDate(value),
            _ => value.ToString()!
        };
    }

    /// <summary>
    /// Formats a DateTime value for Power Query M.
    /// </summary>
    private string FormatMDateTime(object value)
    {
        if (value is DateTime dt)
        {
            return $"#datetime({dt.Year}, {dt.Month}, {dt.Day}, {dt.Hour}, {dt.Minute}, {dt.Second})";
        }
        if (value is DateOnly d)
        {
            return $"#datetime({d.Year}, {d.Month}, {d.Day}, 0, 0, 0)";
        }
        return value.ToString()!;
    }

    /// <summary>
    /// Formats a Date value for Power Query M.
    /// </summary>
    private string FormatMDate(object value)
    {
        if (value is DateTime dt)
        {
            return $"#date({dt.Year}, {dt.Month}, {dt.Day})";
        }
        if (value is DateOnly d)
        {
            return $"#date({d.Year}, {d.Month}, {d.Day})";
        }
        return value.ToString()!;
    }

    /// <summary>
    /// Escapes special characters in a string for Power Query M.
    /// </summary>
    private string EscapeString(string value)
    {
        return value
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\n", "\\n")
            .Replace("\r", "\\r")
            .Replace("\t", "\\t");
    }

    /// <summary>
    /// Maps data type names to Power Query M type expressions.
    /// </summary>
    private string MapToMType(string dataType)
    {
        return dataType.ToUpperInvariant() switch
        {
            "INTEGER" or "INT64" => "Int64.Type",
            "DOUBLE" or "DECIMAL" or "CURRENCY" => "type number", // CURRENCY → number (avoids locale issues)
            "STRING" or "TEXT" => "type text",
            "DATETIME" => "type datetime",
            "DATE" => "type date",
            "BOOLEAN" or "BOOL" => "type logical",
            _ => "type any"
        };
    }

    /// <summary>
    /// Generates a Power Query M expression for a date table using CALENDAR pattern.
    /// </summary>
    public string GenerateDateTableM(
        string tableName,
        DateTime startDate,
        DateTime endDate,
        string? description = null)
    {
        var sb = new StringBuilder();
        
        if (!string.IsNullOrWhiteSpace(description))
        {
            sb.AppendLine($"[ Description = \"{description}\" ]");
        }
        
        sb.AppendLine($"shared {tableName} = let");
        sb.AppendLine($"    StartDate = #date({startDate.Year}, {startDate.Month}, {startDate.Day}),");
        sb.AppendLine($"    EndDate = #date({endDate.Year}, {endDate.Month}, {endDate.Day}),");
        sb.AppendLine("    NumberOfDays = Duration.Days(EndDate - StartDate) + 1,");
        sb.AppendLine("    Dates = List.Dates(StartDate, NumberOfDays, #duration(1, 0, 0, 0)),");
        sb.AppendLine("    TableFromList = Table.FromList(Dates, Splitter.SplitByNothing(), null, null, ExtraValues.Error),");
        sb.AppendLine("    RenamedColumns = Table.RenameColumns(TableFromList, {{\"Column1\", \"Date\"}}),");
        sb.AppendLine("    ChangedType = Table.TransformColumnTypes(RenamedColumns, {{\"Date\", type date}})");
        sb.AppendLine("in");
        sb.AppendLine("    ChangedType;");
        
        return sb.ToString();
    }
}

/// <summary>
/// Column definition for test data generation.
/// </summary>
public class TestDataColumn
{
    public string Name { get; set; } = string.Empty;
    public string DataType { get; set; } = "String";
}

