using System.Data;
using Microsoft.AnalysisServices.AdomdClient;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Analysis;

/// <summary>
/// Service for executing DMV (Dynamic Management View) queries against Analysis Services.
/// DMV queries provide access to VertiPaq storage statistics, memory usage, and metadata.
/// </summary>
public class DmvQueryService
{
    private readonly TomConnectionManager _connectionManager;
    private readonly FileLogger? _logger;

    public DmvQueryService(TomConnectionManager connectionManager, FileLogger? logger = null)
    {
        _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
        _logger = logger;
    }

    /// <summary>
    /// Executes a DMV query and returns results as a DataTable.
    /// </summary>
    /// <param name="query">The DMV query (e.g., "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES")</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>DataTable with query results</returns>
    public async Task<DataTable> ExecuteQueryAsync(string query, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(query))
            throw new ArgumentException("Query cannot be null or empty", nameof(query));

        var connectionString = _connectionManager.ConnectionString;
        if (string.IsNullOrEmpty(connectionString))
            throw new InvalidOperationException("Not connected to Power BI Desktop. Use 'connect_model' first.");

        // Build ADOMD connection string from TOM connection string
        // TOM uses "localhost:PORT", ADOMD needs "Data Source=localhost:PORT"
        var adomdConnectionString = connectionString.Contains("Data Source=") 
            ? connectionString 
            : $"Data Source={connectionString}";

        if (_logger != null)
            await _logger.LogInfoAsync($"[DMV] Executing query: {query.Substring(0, Math.Min(100, query.Length))}...", cancellationToken);

        // Use DataSet with EnforceConstraints=false to avoid constraint errors from DMV data
        var dataSet = new DataSet { EnforceConstraints = false };
        var dataTable = new DataTable();
        dataSet.Tables.Add(dataTable);

        try
        {
            using var connection = new AdomdConnection(adomdConnectionString);
            await Task.Run(() => connection.Open(), cancellationToken);

            using var command = new AdomdCommand(query, connection);
            command.CommandTimeout = 30; // 30 second timeout

            using var reader = await Task.Run(() => command.ExecuteReader(), cancellationToken);
            dataTable.Load(reader);

            if (_logger != null)
                await _logger.LogInfoAsync($"[DMV] Query returned {dataTable.Rows.Count} rows", cancellationToken);

            return dataTable;
        }
        catch (AdomdConnectionException ex)
        {
            // Connection-specific errors (port recycled, server unavailable)
            var errorMessage = $"DMV query failed: {ex.Message}";
            if (_logger != null)
                await _logger.LogErrorAsync(errorMessage, ex, cancellationToken);
            throw new InvalidOperationException(errorMessage, ex);
        }
        catch (AdomdException ex)
        {
            var errorMessage = $"DMV query failed: {ex.Message}";
            if (_logger != null)
                await _logger.LogErrorAsync(errorMessage, ex, cancellationToken);
            throw new InvalidOperationException(errorMessage, ex);
        }
    }

    /// <summary>
    /// Executes a DMV query and returns results as a list of dictionaries.
    /// </summary>
    public virtual async Task<List<Dictionary<string, object?>>> ExecuteQueryAsDictionaryAsync(string query, CancellationToken cancellationToken = default)
    {
        var dataTable = await ExecuteQueryAsync(query, cancellationToken);
        var results = new List<Dictionary<string, object?>>();

        foreach (DataRow row in dataTable.Rows)
        {
            var dict = new Dictionary<string, object?>();
            foreach (DataColumn col in dataTable.Columns)
            {
                dict[col.ColumnName] = row[col] == DBNull.Value ? null : row[col];
            }
            results.Add(dict);
        }

        return results;
    }

    /// <summary>
    /// Gets table storage statistics from VertiPaq.
    /// Note: Power BI Desktop's local AS does NOT support ORDER BY/WHERE/TOP in DMV queries.
    /// Full SSAS/Azure AS supports these, but Desktop's embedded AS engine does not.
    /// Results are sorted in-memory after retrieval.
    /// DMV can return multiple rows per table (partitions/segments) - these are consolidated.
    /// </summary>
    public virtual async Task<List<TableStorageInfo>> GetTableStorageInfoAsync(CancellationToken cancellationToken = default)
    {
        // Power BI Desktop's local AS does NOT support ORDER BY in DMV queries (unlike full SSAS/Azure AS)
        // Use SELECT * because column names vary between AS versions - we'll extract what we need
        const string query = "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES";

        var dataTable = await ExecuteQueryAsync(query, cancellationToken);
        
        // Log available columns for debugging
        var columnNames = dataTable.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        if (_logger != null)
            await _logger.LogInfoAsync($"[DMV] DISCOVER_STORAGE_TABLES columns: {string.Join(", ", columnNames)}", cancellationToken);

        // #region agent log - Hypothesis A: Column Name Verification
        // #endregion

        // DMV can return multiple rows per table (partitions/segments)
        // Consolidate by table name to prevent duplicate key issues downstream
        var tableDict = new Dictionary<string, TableStorageInfo>(StringComparer.OrdinalIgnoreCase);
        var duplicateCount = 0;
        var firstRowLogged = false;

        foreach (DataRow row in dataTable.Rows)
        {
            var tableName = SafeGetString(row, dataTable.Columns, "DIMENSION_NAME");
            if (string.IsNullOrEmpty(tableName)) continue; // Skip null dimension names
            
            var rowCount = SafeGetLong(row, dataTable.Columns, "ROWS_COUNT");
            var dictSize = SafeGetLong(row, dataTable.Columns, "DICTIONARY_SIZE");
            var usedSize = SafeGetLong(row, dataTable.Columns, "USED_SIZE");

            // #region agent log - Hypothesis B/E: Log first 3 rows raw values
            if (!firstRowLogged || tableDict.Count < 3)
            {
                try
                {
                    var rawValues = new Dictionary<string, object?>();
                    foreach (DataColumn col in dataTable.Columns)
                    {
                        var val = row[col];
                        rawValues[col.ColumnName] = val == DBNull.Value ? "DBNull" : val?.ToString();
                    }
                }
                catch { }
                firstRowLogged = true;
            }
            // #endregion
            
            if (tableDict.TryGetValue(tableName, out var existing))
            {
                // Consolidate: take max row count, sum sizes
                existing.RowCount = Math.Max(existing.RowCount, rowCount);
                existing.DictionarySize += dictSize;
                existing.UsedSize += usedSize;
                duplicateCount++;
            }
            else
            {
                tableDict[tableName] = new TableStorageInfo
                {
                    TableId = SafeGetString(row, dataTable.Columns, "TABLE_ID"),
                    TableName = tableName,
                    RowCount = rowCount,
                    DictionarySize = dictSize,
                    UsedSize = usedSize
                };
            }
        }

        // #region agent log - Hypothesis D: Final aggregated values
        try
        {
            var sampleTables = tableDict.Values.Take(5).Select(t => new { t.TableName, t.RowCount, t.DictionarySize, t.UsedSize, t.SizeMb }).ToList();
        }
        catch { }
        // #endregion

        if (duplicateCount > 0 && _logger != null)
            await _logger.LogInfoAsync($"[DMV] Consolidated {duplicateCount} duplicate table entries from {dataTable.Rows.Count} DMV rows into {tableDict.Count} unique tables", cancellationToken);

        // Sort by size descending (Power BI Desktop local AS doesn't support ORDER BY in DMV)
        return tableDict.Values.OrderByDescending(t => t.UsedSize).ToList();
    }

    // Helper methods to safely read columns that may not exist
    private static string SafeGetString(DataRow row, DataColumnCollection columns, string columnName)
    {
        if (!columns.Contains(columnName)) return string.Empty;
        return row[columnName]?.ToString() ?? string.Empty;
    }

    private static long SafeGetLong(DataRow row, DataColumnCollection columns, string columnName)
    {
        if (!columns.Contains(columnName))
        {
            // #region agent log - Hypothesis A: Column not found
            // #endregion
            return 0;
        }
        var value = row[columnName];
        if (value == null || value == DBNull.Value)
        {
            // #region agent log - Hypothesis B: Null value
            // #endregion
            return 0;
        }
        return Convert.ToInt64(value);
    }

    /// <summary>
    /// Gets column storage statistics from VertiPaq.
    /// Note: Power BI Desktop's local AS does NOT support ORDER BY/WHERE/TOP in DMV queries.
    /// Full SSAS/Azure AS supports these, but Desktop's embedded AS engine does not.
    /// Results are sorted in-memory after retrieval.
    /// DMV can return multiple rows per column (segments) - these are consolidated.
    /// </summary>
    public async Task<List<ColumnStorageInfo>> GetColumnStorageInfoAsync(CancellationToken cancellationToken = default)
    {
        // Power BI Desktop's local AS does NOT support ORDER BY in DMV queries (unlike full SSAS/Azure AS)
        // Use SELECT * because column names vary between AS versions
        const string query = "SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLE_COLUMNS";

        var dataTable = await ExecuteQueryAsync(query, cancellationToken);
        
        // Log available columns for debugging
        var columnNames = dataTable.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
        if (_logger != null)
            await _logger.LogInfoAsync($"[DMV] DISCOVER_STORAGE_TABLE_COLUMNS columns: {string.Join(", ", columnNames)}", cancellationToken);

        // #region agent log - Hypothesis A/E: Column storage columns verification
        // #endregion

        // DMV can return multiple rows per column (segments)
        // Consolidate by table.column composite key to prevent duplicate key issues downstream
        var columnDict = new Dictionary<string, ColumnStorageInfo>(StringComparer.OrdinalIgnoreCase);
        var duplicateCount = 0;
        var firstRowsLogged = 0;

        foreach (DataRow row in dataTable.Rows)
        {
            var tableName = SafeGetString(row, dataTable.Columns, "DIMENSION_NAME");
            if (string.IsNullOrEmpty(tableName)) continue; // Skip null dimension names
            
            var columnName = SafeGetString(row, dataTable.Columns, "ATTRIBUTE_NAME");
            var compositeKey = $"{tableName}.{columnName}";
            var dictSize = SafeGetLong(row, dataTable.Columns, "DICTIONARY_SIZE");

            // #region agent log - Hypothesis B/E: Log first 3 column storage rows
            if (firstRowsLogged < 3)
            {
                try
                {
                    var rawValues = new Dictionary<string, object?>();
                    foreach (DataColumn col in dataTable.Columns)
                    {
                        var val = row[col];
                        rawValues[col.ColumnName] = val == DBNull.Value ? "DBNull" : val?.ToString();
                    }
                    firstRowsLogged++;
                }
                catch { }
            }
            // #endregion
            
            if (columnDict.TryGetValue(compositeKey, out var existing))
            {
                // Consolidate: sum dictionary sizes from segments
                existing.DictionarySize += dictSize;
                duplicateCount++;
            }
            else
            {
                columnDict[compositeKey] = new ColumnStorageInfo
                {
                    TableId = SafeGetString(row, dataTable.Columns, "TABLE_ID"),
                    TableName = tableName,
                    ColumnId = SafeGetString(row, dataTable.Columns, "COLUMN_ID"),
                    ColumnName = columnName,
                    DataType = SafeGetString(row, dataTable.Columns, "DATATYPE"),
                    DictionarySize = dictSize,
                    Encoding = SafeGetString(row, dataTable.Columns, "COLUMN_ENCODING"),
                    ColumnType = SafeGetString(row, dataTable.Columns, "COLUMN_TYPE")
                };
            }
        }

        // #region agent log - Hypothesis D: Column storage summary
        try
        {
            var sampleColumns = columnDict.Values.Take(5).Select(c => new { c.TableName, c.ColumnName, c.DictionarySize, c.DictionarySizeKb }).ToList();
        }
        catch { }
        // #endregion

        if (duplicateCount > 0 && _logger != null)
            await _logger.LogInfoAsync($"[DMV] Consolidated {duplicateCount} duplicate column entries from {dataTable.Rows.Count} DMV rows into {columnDict.Count} unique columns", cancellationToken);

        // Sort by dictionary size descending (Power BI Desktop local AS doesn't support ORDER BY in DMV)
        return columnDict.Values.OrderByDescending(c => c.DictionarySize).ToList();
    }

    /// <summary>
    /// Gets a summary of model storage from VertiPaq.
    /// Note: Power BI Desktop's DISCOVER_STORAGE_TABLES DMV does NOT have DICTIONARY_SIZE/USED_SIZE columns.
    /// Table sizes are calculated by aggregating column-level dictionary sizes from DISCOVER_STORAGE_TABLE_COLUMNS.
    /// </summary>
    public async Task<VertiPaqModelSummary> GetModelSummaryAsync(CancellationToken cancellationToken = default)
    {
        var tables = await GetTableStorageInfoAsync(cancellationToken);
        var columns = await GetColumnStorageInfoAsync(cancellationToken);

        // #region agent log - Pre-aggregation sizes
        // #endregion

        // Power BI Desktop's DISCOVER_STORAGE_TABLES does NOT have DICTIONARY_SIZE/USED_SIZE columns.
        // We need to aggregate column-level dictionary sizes per table to get accurate table sizes.
        var columnSizesByTable = columns
            .GroupBy(c => c.TableName, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.Sum(c => c.DictionarySize),
                StringComparer.OrdinalIgnoreCase);

        // Update table DictionarySize from aggregated column sizes
        foreach (var table in tables)
        {
            if (columnSizesByTable.TryGetValue(table.TableName, out var aggregatedSize))
            {
                table.DictionarySize = aggregatedSize;
                // UsedSize can also use the aggregated dictionary size as fallback
                if (table.UsedSize == 0)
                    table.UsedSize = aggregatedSize;
            }
        }

        // Re-sort tables by size after aggregation
        var sortedTables = tables.OrderByDescending(t => t.UsedSize > 0 ? t.UsedSize : t.DictionarySize).ToList();

        var totalDictSize = sortedTables.Sum(t => t.DictionarySize);
        var totalUsedSize = sortedTables.Sum(t => t.UsedSize);

        // #region agent log - Post-aggregation sizes
        // #endregion

        return new VertiPaqModelSummary
        {
            TotalTables = sortedTables.Count,
            TotalColumns = columns.Count,
            TotalRows = sortedTables.Sum(t => t.RowCount),
            TotalDictionarySize = totalDictSize,
            TotalUsedSize = totalUsedSize,
            Tables = sortedTables,
            Columns = columns
        };
    }
}

/// <summary>
/// Table storage information from VertiPaq.
/// </summary>
public class TableStorageInfo
{
    public string TableId { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public long RowCount { get; set; }
    public long DictionarySize { get; set; }
    public long UsedSize { get; set; }

    /// <summary>
    /// Gets the size in MB. Uses UsedSize if available, falls back to DictionarySize.
    /// </summary>
    public double SizeMb => (UsedSize > 0 ? UsedSize : DictionarySize) / (1024.0 * 1024.0);
}

/// <summary>
/// Column storage information from VertiPaq.
/// </summary>
public class ColumnStorageInfo
{
    public string TableId { get; set; } = string.Empty;
    public string TableName { get; set; } = string.Empty;
    public string ColumnId { get; set; } = string.Empty;
    public string ColumnName { get; set; } = string.Empty;
    public string DataType { get; set; } = string.Empty;
    public long DictionarySize { get; set; }
    public string Encoding { get; set; } = string.Empty;
    public string ColumnType { get; set; } = string.Empty;

    /// <summary>
    /// Gets the dictionary size in KB.
    /// </summary>
    public double DictionarySizeKb => DictionarySize / 1024.0;
}

/// <summary>
/// Summary of VertiPaq model storage.
/// </summary>
public class VertiPaqModelSummary
{
    public int TotalTables { get; set; }
    public int TotalColumns { get; set; }
    public long TotalRows { get; set; }
    public long TotalDictionarySize { get; set; }
    public long TotalUsedSize { get; set; }
    public List<TableStorageInfo> Tables { get; set; } = new();
    public List<ColumnStorageInfo> Columns { get; set; } = new();

    /// <summary>
    /// Gets the total size in MB. Uses UsedSize if available, falls back to DictionarySize.
    /// </summary>
    public double TotalSizeMb => (TotalUsedSize > 0 ? TotalUsedSize : TotalDictionarySize) / (1024.0 * 1024.0);
}

