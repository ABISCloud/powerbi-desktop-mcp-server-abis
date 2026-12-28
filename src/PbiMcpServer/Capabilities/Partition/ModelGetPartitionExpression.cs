using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// partition_get_expression tool - Gets the full M expression for a partition
/// </summary>
public class ModelGetPartitionExpression : IMcpCapability
{
    private readonly IPartitionService _partitionService;
    private readonly FileLogger? _logger;

    public ModelGetPartitionExpression(
        IPartitionService partitionService,
        FileLogger? logger = null)
    {
        _partitionService = partitionService ?? throw new ArgumentNullException(nameof(partitionService));
        _logger = logger;
    }

    public string Name => "model.partitionGetExpression";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        string? tableName = null;
        string? partitionName = null;
        int? previewLength = null;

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

            if (parameters.Value.TryGetProperty("previewLength", out var previewElement))
            {
                if (previewElement.ValueKind == JsonValueKind.Number)
                {
                    previewLength = previewElement.GetInt32();
                }
            }

            // Fetch the full expression, then truncate here so we can compare lengths accurately.
            var fullExpression = await _partitionService.GetPartitionExpressionAsync(tableName, partitionName, cancellationToken: cancellationToken);
            var fullLength = fullExpression.Length;

            string expression;
            bool isPreview;
            if (previewLength.HasValue && previewLength.Value > 0 && fullLength > previewLength.Value)
            {
                expression = fullExpression.Substring(0, previewLength.Value);
                isPreview = true;
            }
            else
            {
                expression = fullExpression;
                isPreview = false;
            }

            return new Dictionary<string, object?>
            {
                ["table"] = tableName,
                ["partition"] = partitionName,
                ["expression"] = expression,
                ["length"] = fullLength,
                ["isPreview"] = isPreview,
                ["previewLength"] = isPreview ? previewLength : null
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
                await _logger.LogErrorAsync($"Failed to get partition expression: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

