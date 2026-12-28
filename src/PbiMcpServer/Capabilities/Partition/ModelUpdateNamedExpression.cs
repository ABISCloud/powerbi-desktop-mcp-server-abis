using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// namedexpression_update tool - Updates an existing Shared M expression
/// </summary>
public class ModelUpdateNamedExpression : IMcpCapability
{
    private readonly INamedExpressionService _namedExpressionService;
    private readonly FileLogger? _logger;

    public ModelUpdateNamedExpression(
        INamedExpressionService namedExpressionService,
        FileLogger? logger = null)
    {
        _namedExpressionService = namedExpressionService ?? throw new ArgumentNullException(nameof(namedExpressionService));
        _logger = logger;
    }

    public string Name => "model.namedExpressionUpdate";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        string? name = null;
        string? expression = null;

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

            if (!parameters.Value.TryGetProperty("expression", out var expressionElement))
            {
                throw new ArgumentException("M expression is required");
            }

            expression = expressionElement.GetString();
            if (string.IsNullOrWhiteSpace(expression))
            {
                throw new ArgumentException("M expression cannot be empty");
            }

            await _namedExpressionService.UpdateNamedExpressionAsync(name, expression, cancellationToken);

            return new Dictionary<string, object?>
            {
                ["success"] = true,
                ["name"] = name,
                ["message"] = $"NamedExpression '{name}' updated successfully"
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
                await _logger.LogErrorAsync($"Failed to update NamedExpression: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

