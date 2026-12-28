using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// namedexpression_list tool - Lists all Shared M expressions (NamedExpressions) in the model
/// </summary>
public class ModelListNamedExpressions : IMcpCapability
{
    private readonly INamedExpressionService _namedExpressionService;
    private readonly FileLogger? _logger;

    public ModelListNamedExpressions(
        INamedExpressionService namedExpressionService,
        FileLogger? logger = null)
    {
        _namedExpressionService = namedExpressionService ?? throw new ArgumentNullException(nameof(namedExpressionService));
        _logger = logger;
    }

    public string Name => "model.namedExpressionList";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var expressions = await _namedExpressionService.ListNamedExpressionsAsync(cancellationToken);

            return new Dictionary<string, object?>
            {
                ["expressions"] = expressions.Select(e => new Dictionary<string, object?>
                {
                    ["name"] = e.Name,
                    ["kind"] = e.Kind,
                    ["expressionPreview"] = e.ExpressionPreview,
                    ["expressionLength"] = e.ExpressionLength
                }).ToList(),
                ["count"] = expressions.Count
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
            {
                await _logger.LogErrorAsync($"Failed to list NamedExpressions: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

