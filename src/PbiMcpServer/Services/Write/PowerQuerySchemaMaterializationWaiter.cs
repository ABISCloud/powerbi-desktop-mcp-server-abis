using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Service for waiting and verifying Power Query schema materialization.
/// 
/// CRITICAL: Power BI Desktop does not guarantee immediate schema materialization 
/// for Power Query tables created via TOM in headless sessions. This service polls
/// for schema state (column existence) rather than relying on refresh status.
/// 
/// Schema materialization is triggered by QueryStalenessEvaluator and query evaluation,
/// not by partition refresh itself. In headless automation contexts, these triggers
/// may not occur automatically.
/// </summary>
public class PowerQuerySchemaMaterializationWaiter
{
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;

    public PowerQuerySchemaMaterializationWaiter(
        IModelOperations modelOperations,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations ?? throw new ArgumentNullException(nameof(modelOperations));
        _logger = logger;
    }

    /// <summary>
    /// Waits for schema materialization by polling for column existence.
    /// Returns true if schema is materialized (columns exist), false if timeout.
    /// </summary>
    /// <param name="tableName">Name of the table to check</param>
    /// <param name="maxAttempts">Maximum number of polling attempts (default: 10)</param>
    /// <param name="delayMs">Delay between attempts in milliseconds (default: 500)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>True if schema is materialized, false if timeout</returns>
    public async Task<bool> WaitForSchemaAsync(
        string tableName,
        int maxAttempts = 10,
        int delayMs = 500,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("Table name cannot be empty", nameof(tableName));

        if (_logger != null)
            await _logger.LogInfoAsync(
                $"Waiting for schema materialization for table '{tableName}' (max attempts: {maxAttempts}, delay: {delayMs}ms)...",
                cancellationToken);

        for (int attempt = 1; attempt <= maxAttempts; attempt++)
        {
            // Refresh model to get latest state
            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();

            if (!model.Tables.Contains(tableName))
            {
                if (_logger != null)
                    await _logger.LogWarningAsync(
                        $"Table '{tableName}' not found in model during schema wait (attempt {attempt}/{maxAttempts})",
                        cancellationToken);
                
                if (attempt < maxAttempts)
                {
                    await Task.Delay(delayMs, cancellationToken);
                    continue;
                }
                
                return false;
            }

            var table = model.Tables[tableName];
            
            // Check if schema is materialized (columns exist and have names)
            if (HasMaterializedSchema(table))
            {
                var columnCount = GetUserColumnCount(table);
                
                if (_logger != null)
                    await _logger.LogInfoAsync(
                        $"Schema materialized for table '{tableName}' after {attempt} attempt(s): {columnCount} user column(s) detected",
                        cancellationToken);
                
                return true;
            }

            if (_logger != null && attempt % 3 == 0) // Log every 3rd attempt to avoid spam
            {
                await _logger.LogInfoAsync(
                    $"Schema not yet materialized for table '{tableName}' (attempt {attempt}/{maxAttempts}). Waiting...",
                    cancellationToken);
            }

            if (attempt < maxAttempts)
            {
                await Task.Delay(delayMs, cancellationToken);
            }
        }

        if (_logger != null)
            await _logger.LogWarningAsync(
                $"Schema materialization timeout for table '{tableName}' after {maxAttempts} attempts",
                cancellationToken);

        return false;
    }

    /// <summary>
    /// Gets schema materialization diagnostics for a table.
    /// </summary>
    public Task<SchemaMaterializationDiagnostics> GetDiagnosticsAsync(
        string tableName,
        CancellationToken cancellationToken = default)
    {
        _modelOperations.RefreshModel();
        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();

        var diagnostics = new SchemaMaterializationDiagnostics
        {
            TableName = tableName,
            TableExists = model.Tables.Contains(tableName)
        };

        if (!diagnostics.TableExists)
        {
            diagnostics.FailureMode = SchemaFailureMode.TableNotFound;
            diagnostics.Message = $"Table '{tableName}' not found in model";
            return Task.FromResult(diagnostics);
        }

        var table = model.Tables[tableName];
        diagnostics.PartitionCount = table.Partitions.Count;
        diagnostics.TotalColumnCount = table.Columns.Count;
        diagnostics.UserColumnCount = GetUserColumnCount(table);
        diagnostics.HasMaterializedSchema = HasMaterializedSchema(table);

        // Check partition source type
        if (table.Partitions.Count > 0)
        {
            var partition = table.Partitions[0];
            diagnostics.PartitionSourceType = partition.Source?.GetType().Name ?? "Unknown";
            
            if (partition.Source is MPartitionSource mSource)
            {
                diagnostics.HasMExpression = !string.IsNullOrWhiteSpace(mSource.Expression);
                diagnostics.MExpressionLength = mSource.Expression?.Length ?? 0;
            }
        }

        // Determine failure mode
        if (diagnostics.HasMaterializedSchema)
        {
            diagnostics.FailureMode = SchemaFailureMode.None;
            diagnostics.Message = $"Schema is materialized: {diagnostics.UserColumnCount} user column(s)";
        }
        else if (diagnostics.TotalColumnCount == 0)
        {
            diagnostics.FailureMode = SchemaFailureMode.SchemaNotMaterialized;
            diagnostics.Message = "Schema not materialized: No columns detected. Power BI Desktop has not evaluated the M expression to infer column structure.";
        }
        else
        {
            diagnostics.FailureMode = SchemaFailureMode.PartialSchema;
            diagnostics.Message = $"Partial schema: {diagnostics.TotalColumnCount} total column(s), {diagnostics.UserColumnCount} user column(s)";
        }

        return Task.FromResult(diagnostics);
    }

    /// <summary>
    /// Checks if a table has a materialized schema (columns exist and have names).
    /// </summary>
    private bool HasMaterializedSchema(Table table)
    {
        if (table.Columns.Count == 0)
            return false;

        // Check that columns have names (not just system columns)
        var userColumns = GetUserColumns(table);
        return userColumns.Count > 0;
    }

    /// <summary>
    /// Gets user-visible columns (excludes hidden columns and system columns like RowNumber).
    /// </summary>
    private List<Column> GetUserColumns(Table table)
    {
        return table.Columns.Cast<Column>()
            .Where(c => !c.IsHidden && 
                       !string.IsNullOrWhiteSpace(c.Name) &&
                       !c.Name.StartsWith("RowNumber", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    /// <summary>
    /// Gets count of user-visible columns.
    /// </summary>
    private int GetUserColumnCount(Table table)
    {
        return GetUserColumns(table).Count;
    }
}

/// <summary>
/// Diagnostics for schema materialization state.
/// </summary>
public class SchemaMaterializationDiagnostics
{
    public string TableName { get; set; } = string.Empty;
    public bool TableExists { get; set; }
    public int PartitionCount { get; set; }
    public string PartitionSourceType { get; set; } = string.Empty;
    public bool HasMExpression { get; set; }
    public int MExpressionLength { get; set; }
    public int TotalColumnCount { get; set; }
    public int UserColumnCount { get; set; }
    public bool HasMaterializedSchema { get; set; }
    public SchemaFailureMode FailureMode { get; set; }
    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Failure modes for schema materialization.
/// </summary>
public enum SchemaFailureMode
{
    None,
    TableNotFound,
    SchemaNotMaterialized,
    PartialSchema
}

