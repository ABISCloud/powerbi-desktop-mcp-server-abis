using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// partition_get tool - Gets detailed metadata for a specific partition
/// </summary>
public class ModelGetPartition : IMcpCapability
{
    private readonly IPartitionService _partitionService;
    private readonly FileLogger? _logger;

    public ModelGetPartition(
        IPartitionService partitionService,
        FileLogger? logger = null)
    {
        _partitionService = partitionService ?? throw new ArgumentNullException(nameof(partitionService));
        _logger = logger;
    }

    public string Name => "model.partitionGet";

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

            var partition = await _partitionService.GetPartitionAsync(tableName, partitionName, cancellationToken);

            return new Dictionary<string, object?>
            {
                ["table"] = partition.Table,
                ["name"] = partition.Name,
                ["type"] = partition.Type,
                ["storageMode"] = partition.StorageMode,
                ["mode"] = partition.Mode,
                ["sourceType"] = partition.SourceType,
                ["expressionPreview"] = partition.ExpressionPreview,
                ["expressionLength"] = partition.ExpressionLength,
                ["createdTime"] = partition.CreatedTime,
                ["modifiedTime"] = partition.ModifiedTime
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
                await _logger.LogErrorAsync($"Failed to get partition: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

