using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Schema inspection service for Power Query tables.
/// Provides consistent definition of schema state across the codebase.
/// Reuses PowerQuerySchemaMaterializationWaiter logic for consistency.
/// </summary>
public class PowerQuerySchemaInspector : IPowerQuerySchemaInspector
{
    private readonly PowerQuerySchemaMaterializationWaiter _schemaWaiter;

    public PowerQuerySchemaInspector(IModelOperations modelOperations, FileLogger? logger = null)
    {
        _schemaWaiter = new PowerQuerySchemaMaterializationWaiter(modelOperations, logger);
    }

    public async Task<SchemaProbe> ProbeAsync(string tableName, CancellationToken cancellationToken = default)
    {
        var diagnostics = await _schemaWaiter.GetDiagnosticsAsync(tableName, cancellationToken);
        
        // Map diagnostics to SchemaProbe
        return new SchemaProbe(
            TableExists: diagnostics.TableExists,
            IsPowerQueryTable: diagnostics.PartitionSourceType == "MPartitionSource",
            HasMExpression: diagnostics.HasMExpression,
            PartitionCount: diagnostics.PartitionCount,
            HasMaterializedSchema: diagnostics.HasMaterializedSchema,
            UserColumnCount: diagnostics.UserColumnCount,
            FailureMode: diagnostics.FailureMode.ToString()
        );
    }
}

