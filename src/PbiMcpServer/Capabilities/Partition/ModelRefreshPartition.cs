using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// partition_refresh tool - Refreshes a specific partition
/// </summary>
public class ModelRefreshPartition : IMcpCapability
{
    private readonly IPartitionService _partitionService;
    private readonly FileLogger? _logger;

    public ModelRefreshPartition(
        IPartitionService partitionService,
        FileLogger? logger = null)
    {
        _partitionService = partitionService ?? throw new ArgumentNullException(nameof(partitionService));
        _logger = logger;
    }

    public string Name => "model.partitionRefresh";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        string? tableName = null;
        string? partitionName = null;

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

            if (!parameters.Value.TryGetProperty("partition", out var partitionElement))
            {
                throw new ArgumentException("Partition name is required");
            }

            partitionName = partitionElement.GetString();
            if (string.IsNullOrWhiteSpace(partitionName))
            {
                throw new ArgumentException("Partition name cannot be empty");
            }

            var result = await _partitionService.RefreshPartitionAsync(tableName, partitionName, cancellationToken);

            return new Dictionary<string, object?>
            {
                ["success"] = result.Success,
                ["errorCode"] = result.ErrorCode,
                ["message"] = result.Message,
                ["retryable"] = result.Retryable,
                ["partitionsSucceeded"] = result.PartitionsSucceeded,
                ["partitionsFailed"] = result.PartitionsFailed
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
                await _logger.LogErrorAsync($"Failed to refresh partition: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

