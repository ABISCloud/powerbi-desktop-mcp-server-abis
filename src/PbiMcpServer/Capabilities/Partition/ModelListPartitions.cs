using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// partition_list tool - Lists all partitions for a table or all tables
/// </summary>
public class ModelListPartitions : IMcpCapability
{
    private readonly IPartitionService _partitionService;
    private readonly FileLogger? _logger;

    public ModelListPartitions(
        IPartitionService partitionService,
        FileLogger? logger = null)
    {
        _partitionService = partitionService ?? throw new ArgumentNullException(nameof(partitionService));
        _logger = logger;
    }

    public string Name => "model.partitionList";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        string? tableName = null;

        try
        {
            if (parameters.HasValue && parameters.Value.TryGetProperty("table", out var tableElement))
            {
                tableName = tableElement.GetString();
                if (string.IsNullOrWhiteSpace(tableName))
                {
                    tableName = null; // Empty string means list all
                }
            }

            var partitions = await _partitionService.ListPartitionsAsync(tableName, cancellationToken);

            return new Dictionary<string, object?>
            {
                ["partitions"] = partitions.Select(p => new Dictionary<string, object?>
                {
                    ["table"] = p.Table,
                    ["name"] = p.Name,
                    ["type"] = p.Type,
                    ["storageMode"] = p.StorageMode,
                    ["mode"] = p.Mode,
                    ["sourceType"] = p.SourceType,
                    ["expressionPreview"] = p.ExpressionPreview,
                    ["expressionLength"] = p.ExpressionLength,
                    ["createdTime"] = p.CreatedTime,
                    ["modifiedTime"] = p.ModifiedTime
                }).ToList(),
                ["count"] = partitions.Count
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
                await _logger.LogErrorAsync($"Failed to list partitions: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

