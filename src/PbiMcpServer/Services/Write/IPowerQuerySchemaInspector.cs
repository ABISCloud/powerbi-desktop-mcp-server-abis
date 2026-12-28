namespace PbiMcpServer.Services.Write;

/// <summary>
/// Schema inspection service for Power Query tables.
/// Provides consistent definition of schema state across the codebase.
/// </summary>
public interface IPowerQuerySchemaInspector
{
    /// <summary>
    /// Probes a table to determine its schema state.
    /// </summary>
    /// <param name="tableName">Name of the table to probe</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Schema probe result with detailed state information</returns>
    Task<SchemaProbe> ProbeAsync(string tableName, CancellationToken cancellationToken = default);
}

/// <summary>
/// Schema probe result containing detailed state information about a Power Query table.
/// </summary>
public record SchemaProbe(
    bool TableExists,
    bool IsPowerQueryTable,
    bool HasMExpression,
    int PartitionCount,
    bool HasMaterializedSchema,
    int UserColumnCount,
    string FailureMode
);

