using System.Data;
using Microsoft.AnalysisServices.AdomdClient;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Models.Analysis;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Analysis;

/// <summary>
/// Service for executing DAX queries against Analysis Services.
/// </summary>
public class DaxQueryService
{
    private const string RowCountFieldName = "__row_count";
    private readonly TomConnectionManager _connectionManager;
    private readonly FileLogger? _logger;

    public DaxQueryService(TomConnectionManager connectionManager, FileLogger? logger = null)
    {
        _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
        _logger = logger;
    }

    /// <summary>
    /// Executes a DAX query and returns results as a DataTable.
    /// </summary>
    public virtual async Task<DataTable> ExecuteQueryAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new ArgumentException("Query cannot be null or empty", nameof(query));

        var connectionString = _connectionManager.ConnectionString;
        if (string.IsNullOrEmpty(connectionString))
            throw new InvalidOperationException("Not connected to Power BI Desktop. Use 'connect_model' first.");

        var adomdConnectionString = connectionString.Contains("Data Source=")
            ? connectionString
            : $"Data Source={connectionString}";

        if (_logger != null)
            await _logger.LogInfoAsync($"[DAX] Executing query: {query.Substring(0, Math.Min(100, query.Length))}...", cancellationToken);

        var dataSet = new DataSet { EnforceConstraints = false };
        var dataTable = new DataTable();
        dataSet.Tables.Add(dataTable);

        try
        {
            using var connection = new AdomdConnection(adomdConnectionString);
            await Task.Run(() => connection.Open(), cancellationToken);

            using var command = new AdomdCommand(query, connection);
            command.CommandTimeout = 60;

            using var reader = await Task.Run(() => command.ExecuteReader(), cancellationToken);
            dataTable.Load(reader);

            if (_logger != null)
                await _logger.LogInfoAsync($"[DAX] Query returned {dataTable.Rows.Count} rows", cancellationToken);

            return dataTable;
        }
        catch (AdomdConnectionException ex)
        {
            var errorMessage = $"DAX query failed: {ex.Message}";
            if (_logger != null)
                await _logger.LogErrorAsync(errorMessage, ex, cancellationToken);
            throw new InvalidOperationException(errorMessage, ex);
        }
        catch (AdomdException ex)
        {
            var errorMessage = $"DAX query failed: {ex.Message}";
            if (_logger != null)
                await _logger.LogErrorAsync(errorMessage, ex, cancellationToken);
            throw new InvalidOperationException(errorMessage, ex);
        }
    }

    /// <summary>
    /// Get DISTINCTCOUNT for ALL columns in a table via a single DAX query.
    /// </summary>
    public virtual async Task<TableCardinalityResult> GetTableCardinalityAsync(
        string tableName,
        IEnumerable<string> columnNames,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("tableName is required.", nameof(tableName));

        var columnList = NormalizeColumnList(columnNames);
        if (columnList.Count == 0)
            throw new ArgumentException("At least one column name is required.", nameof(columnNames));

        var tableRef = $"'{EscapeDaxIdentifier(tableName)}'";
        var fieldName = GetRowCountFieldName(columnList);

        var expressions = new List<string>
        {
            $"\"{EscapeDaxString(fieldName)}\", COUNTROWS({tableRef})"
        };

        foreach (var columnName in columnList)
        {
            var escapedLabel = EscapeDaxString(columnName);
            var escapedColumn = EscapeDaxColumnName(columnName);
            expressions.Add($"\"{escapedLabel}\", DISTINCTCOUNT({tableRef}[{escapedColumn}])");
        }

        var query = $"EVALUATE ROW(\n    {string.Join(",\n    ", expressions)}\n)";

        var dataTable = await ExecuteQueryAsync(query, cancellationToken);
        if (dataTable.Rows.Count != 1)
            throw new InvalidOperationException($"DAX query returned {dataTable.Rows.Count} rows; expected 1.");

        var row = dataTable.Rows[0];
        var rowCount = ReadLong(row, dataTable.Columns, fieldName);
        var columnDistinctCounts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        foreach (var columnName in columnList)
        {
            var value = ReadLong(row, dataTable.Columns, columnName);
            columnDistinctCounts[columnName] = value;
        }

        return new TableCardinalityResult
        {
            TableName = tableName,
            RowCount = rowCount,
            ColumnDistinctCounts = columnDistinctCounts
        };
    }

    private static List<string> NormalizeColumnList(IEnumerable<string> columnNames)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var columnName in columnNames ?? Enumerable.Empty<string>())
        {
            if (string.IsNullOrWhiteSpace(columnName))
                continue;

            if (seen.Add(columnName))
                result.Add(columnName);
        }

        return result;
    }

    private static string GetRowCountFieldName(IEnumerable<string> columnNames)
    {
        var fieldName = RowCountFieldName;
        if (!columnNames.Any(c => string.Equals(c, fieldName, StringComparison.OrdinalIgnoreCase)))
            return fieldName;

        return "__row_count__";
    }

    private static string EscapeDaxIdentifier(string value)
    {
        return value.Replace("'", "''").Replace("]", "]]");
    }

    private static string EscapeDaxColumnName(string value)
    {
        // Column names inside brackets only need bracket escaping, not quote escaping
        return value.Replace("]", "]]");
    }

    private static string EscapeDaxString(string value)
    {
        return value.Replace("\"", "\"\"");
    }

    private static long ReadLong(DataRow row, DataColumnCollection columns, string columnName)
    {
        if (!columns.Contains(columnName))
            throw new InvalidOperationException($"DAX query result is missing expected column '{columnName}'.");

        var value = row[columnName];
        if (value == null || value == DBNull.Value)
            return 0;

        return Convert.ToInt64(value);
    }
}
