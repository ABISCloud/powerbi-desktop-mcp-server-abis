using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Validation;

namespace PbiMcpServer.Infrastructure.Validation.Tiered;

/// <summary>
/// Tier 1 (Authoritative) validator for DAX expressions using TOM API.
/// 
/// Provides authoritative validation using Microsoft's DAX parser.
/// Requires model connection and creates temporary objects (cleaned up).
/// 
/// This tier should only be invoked when:
/// - Model state is CLEAN
/// - Write lease is held (if applicable)
/// - User acknowledges side effects
/// </summary>
public class AuthoritativeDaxValidator : IExpressionValidator
{
    private readonly DaxExpressionValidator _daxValidator;

    public AuthoritativeDaxValidator()
    {
        _daxValidator = new DaxExpressionValidator();
    }

    public ValidationTier Tier => ValidationTier.Authoritative;

    public ExpressionLanguage SupportedLanguage => ExpressionLanguage.DAX;

    public bool IsAvailable(ExpressionContext context)
    {
        // Tier 1 requires model connection
        return context.Language == ExpressionLanguage.DAX &&
               context.Model != null &&
               !string.IsNullOrWhiteSpace(context.Expression);
    }

    public async Task<ExpressionValidationResult> ValidateAsync(ExpressionContext context, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable(context))
        {
            throw new InvalidOperationException(
                $"AuthoritativeDaxValidator requires model connection. " +
                $"Model: {(context.Model == null ? "null" : "provided")}, " +
                $"Language: {context.Language}");
        }

        // Map ExpressionType to DaxValidationType
        var daxValidationType = context.Type switch
        {
            ExpressionType.Measure => DaxValidationType.Measure,
            ExpressionType.CalculatedColumn => DaxValidationType.CalculatedColumn,
            ExpressionType.TableExpression => DaxValidationType.TableExpression,
            _ => DaxValidationType.Measure
        };

        // Use TOM-based validation (Tier 1)
        // Model is guaranteed non-null by IsAvailable check
        var result = _daxValidator.ValidateWithTom(context.Expression, context.Model!, daxValidationType);

        return await Task.FromResult(new ExpressionValidationResult
        {
            IsValid = result.IsValid,
            Errors = result.Errors.ToList(),
            Warnings = result.Warnings.ToList(),
            Tier = ValidationTier.Authoritative,
            ValidationMethod = "TOM (Microsoft DAX Parser)"
        });
    }
}

