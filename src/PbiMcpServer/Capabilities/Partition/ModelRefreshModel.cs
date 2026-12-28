using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// model_refresh tool - Refreshes all tables in the model (full model refresh)
/// 
/// This is equivalent to clicking "Update schema and data" button in Power BI Desktop.
/// After creating multiple Power Query tables, calling this may help materialize schemas
/// by triggering a full model refresh that processes all queries together.
/// </summary>
public class ModelRefreshModel : IMcpCapability
{
    private readonly IPartitionService _partitionService;
    private readonly IPowerQuerySchemaInspector? _schemaInspector;
    private readonly FileLogger? _logger;

    public ModelRefreshModel(
        IPartitionService partitionService,
        IPowerQuerySchemaInspector? schemaInspector = null,
        FileLogger? logger = null)
    {
        _partitionService = partitionService ?? throw new ArgumentNullException(nameof(partitionService));
        _schemaInspector = schemaInspector;
        _logger = logger;
    }

    public string Name => "model.refresh";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Triggering full model refresh (equivalent to 'Update schema and data' button)...", cancellationToken);

            var result = await _partitionService.RefreshModelAsync(cancellationToken);

            // Note: Schema summary would require access to model operations
            // For now, we provide guidance in the response message
            // Users can check individual table schema state via table_refresh or other operations

            var response = new Dictionary<string, object?>
            {
                ["success"] = result.Success,
                ["errorCode"] = result.ErrorCode,
                ["message"] = result.Message,
                ["retryable"] = result.Retryable,
                ["partitionsSucceeded"] = result.PartitionsSucceeded,
                ["partitionsFailed"] = result.PartitionsFailed,
                ["refreshType"] = "schema_and_data", // Both schema and data are refreshed
                ["note"] = "Full model refresh completed (schema and data). This is equivalent to clicking 'Update schema and data' button in Power BI Desktop. Refresh execution was triggered and model state was synced. For Power Query tables with pending schemas, Desktop Commit (Transform Data → Close & Apply) may still be required."
            };

            return response;
        }
        catch (Exception ex)
        {
            if (_logger != null)
            {
                await _logger.LogErrorAsync($"Failed to refresh model: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

