using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// namedexpression_get tool - Gets the full M expression for a NamedExpression
/// </summary>
public class ModelGetNamedExpression : IMcpCapability
{
    private readonly INamedExpressionService _namedExpressionService;
    private readonly FileLogger? _logger;

    public ModelGetNamedExpression(
        INamedExpressionService namedExpressionService,
        FileLogger? logger = null)
    {
        _namedExpressionService = namedExpressionService ?? throw new ArgumentNullException(nameof(namedExpressionService));
        _logger = logger;
    }

    public string Name => "model.namedExpressionGet";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        string? name = null;

        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("name", out var nameElement))
            {
                throw new ArgumentException("NamedExpression name is required");
            }

            name = nameElement.GetString();
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("NamedExpression name cannot be empty");
            }

            var expression = await _namedExpressionService.GetNamedExpressionAsync(name, cancellationToken);

            return new Dictionary<string, object?>
            {
                ["name"] = expression.Name,
                ["kind"] = expression.Kind,
                ["expression"] = expression.Expression,
                ["length"] = expression.ExpressionLength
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
                await _logger.LogErrorAsync($"Failed to get NamedExpression: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

