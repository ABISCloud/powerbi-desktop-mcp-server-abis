using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// table_refresh tool - Refreshes all partitions in a table
/// 
/// SCHEMA-AWARE: For Power Query tables with pending schema, refresh is blocked
/// with a clear error message. Refresh only proceeds if schema is materialized.
/// </summary>
public class ModelRefreshTable : IMcpCapability
{
    private readonly IPartitionService _partitionService;
    private readonly IPowerQuerySchemaInspector _schemaInspector;
    private readonly FileLogger? _logger;

    public ModelRefreshTable(
        IPartitionService partitionService,
        IPowerQuerySchemaInspector schemaInspector,
        FileLogger? logger = null)
    {
        _partitionService = partitionService ?? throw new ArgumentNullException(nameof(partitionService));
        _schemaInspector = schemaInspector ?? throw new ArgumentNullException(nameof(schemaInspector));
        _logger = logger;
    }

    public string Name => "model.tableRefresh";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        string? tableName = null;

        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("table", out var tableElement))
            {
                throw new ArgumentException("Table name is required");
            }

            tableName = tableElement.GetString();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new ArgumentException("Table name cannot be empty");
            }

            // SCHEMA-AWARE: Probe schema state before refreshing
            // For Power Query tables with pending schema, refresh cannot produce columns
            var probe = await _schemaInspector.ProbeAsync(tableName, cancellationToken);
            
            if (!probe.TableExists)
            {
                return new Dictionary<string, object?>
                {
                    ["success"] = false,
                    ["errorCode"] = "TableNotFound",
                    ["message"] = $"Table '{tableName}' not found",
                    ["retryable"] = false
                };
            }
            
            // Block refresh if Power Query table schema is pending
            if (probe.IsPowerQueryTable && !probe.HasMaterializedSchema)
            {
                if (_logger != null)
                    await _logger.LogWarningAsync(
                        $"Refresh blocked for Power Query table '{tableName}' with pending schema. Desktop Commit required.",
                        cancellationToken);
                
                return new Dictionary<string, object?>
                {
                    ["success"] = false,
                    ["errorCode"] = "SchemaNotMaterialized",
                    ["message"] = "Power Query table schema is not materialized. Desktop Commit required (Transform Data → Close & Apply).",
                    ["retryable"] = false,
                    ["schemaState"] = "pending",
                    ["requiredPhase"] = "desktop_commit",
                    ["nextStep"] = "Open Power BI Desktop → Transform Data → Close & Apply",
                    ["diagnostics"] = new Dictionary<string, object?>
                    {
                        ["isPowerQueryTable"] = probe.IsPowerQueryTable,
                        ["hasMExpression"] = probe.HasMExpression,
                        ["userColumnCount"] = probe.UserColumnCount,
                        ["failureMode"] = probe.FailureMode
                    }
                };
            }

            // Schema is materialized (or not a Power Query table) - proceed with refresh
            var result = await _partitionService.RefreshTableAsync(tableName, cancellationToken);

            // Get updated schema state after refresh
            var postRefreshProbe = await _schemaInspector.ProbeAsync(tableName, cancellationToken);

            return new Dictionary<string, object?>
            {
                ["success"] = result.Success,
                ["errorCode"] = result.ErrorCode,
                ["message"] = result.Message,
                ["retryable"] = result.Retryable,
                ["partitionsSucceeded"] = result.PartitionsSucceeded,
                ["partitionsFailed"] = result.PartitionsFailed,
                ["schemaState"] = postRefreshProbe.HasMaterializedSchema ? "materialized" : "pending",
                ["userColumnCount"] = postRefreshProbe.UserColumnCount
            };
        }
        catch (ArgumentException)
        {
            throw; // Re-throw validation errors as-is
        }
        catch (Exception ex)
        {
            if (_logger != null)
            {
                await _logger.LogErrorAsync($"Failed to refresh table: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

