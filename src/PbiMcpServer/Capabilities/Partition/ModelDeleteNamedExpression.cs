using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;

namespace PbiMcpServer.Capabilities.Partition;

/// <summary>
/// namedexpression_delete tool - Deletes a Shared M expression
/// </summary>
public class ModelDeleteNamedExpression : IMcpCapability
{
    private readonly INamedExpressionService _namedExpressionService;
    private readonly FileLogger? _logger;

    public ModelDeleteNamedExpression(
        INamedExpressionService namedExpressionService,
        FileLogger? logger = null)
    {
        _namedExpressionService = namedExpressionService ?? throw new ArgumentNullException(nameof(namedExpressionService));
        _logger = logger;
    }

    public string Name => "model.namedExpressionDelete";

    public async Task<object?> HandleAsync(
        JsonElement? parameters,
        CancellationToken cancellationToken = default)
    {
        string? name = null;
        bool confirm = false;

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

            if (parameters.Value.TryGetProperty("confirm", out var confirmElement))
            {
                confirm = confirmElement.GetBoolean();
            }

            // Check dependencies (best-effort)
            var dependentPartitions = await _namedExpressionService.GetDependentPartitionsAsync(name, cancellationToken);
            
            var warnings = new List<string>();
            if (dependentPartitions.Count > 0)
            {
                warnings.Add($"{DependencyDetectionWarnings.StandardWarning}");
                warnings.Add($"Found {dependentPartitions.Count} potential reference(s): {string.Join(", ", dependentPartitions)}");
            }

            await _namedExpressionService.DeleteNamedExpressionAsync(name, confirm, cancellationToken);

            var response = new Dictionary<string, object?>
            {
                ["success"] = true,
                ["name"] = name,
                ["message"] = $"NamedExpression '{name}' deleted successfully"
            };

            if (warnings.Count > 0)
            {
                response["warnings"] = warnings;
            }

            return response;
        }
        catch (ArgumentException)
        {
            throw; // Re-throw validation errors as-is
        }
        catch (Exception ex)
        {
            if (_logger != null)
            {
                await _logger.LogErrorAsync($"Failed to delete NamedExpression: {ex.Message}", ex, cancellationToken);
            }
            throw;
        }
    }
}

