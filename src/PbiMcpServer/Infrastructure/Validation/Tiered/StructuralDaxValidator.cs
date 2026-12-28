using PbiMcpServer.Infrastructure.Validation;

namespace PbiMcpServer.Infrastructure.Validation.Tiered;

/// <summary>
/// Tier 0 (Structural) validator for DAX expressions.
/// 
/// Provides fast, deterministic validation with zero side effects.
/// Checks: empty expressions, balanced delimiters, basic syntax structure.
/// 
/// This is the first tier in the validation chain - always runs before Tier 1.
/// </summary>
public class StructuralDaxValidator : IExpressionValidator
{
    private readonly DaxExpressionValidator _daxValidator;

    public StructuralDaxValidator()
    {
        _daxValidator = new DaxExpressionValidator();
    }

    public ValidationTier Tier => ValidationTier.Structural;

    public ExpressionLanguage SupportedLanguage => ExpressionLanguage.DAX;

    public bool IsAvailable(ExpressionContext context)
    {
        // Tier 0 is always available - no model connection required
        return context.Language == ExpressionLanguage.DAX && 
               !string.IsNullOrWhiteSpace(context.Expression);
    }

    public Task<ExpressionValidationResult> ValidateAsync(ExpressionContext context, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable(context))
        {
            throw new InvalidOperationException($"StructuralDaxValidator cannot validate {context.Language} expressions");
        }

        // Use existing regex-based validation (Tier 0)
        var result = _daxValidator.Validate(context.Expression);

        return Task.FromResult(new ExpressionValidationResult
        {
            IsValid = result.IsValid,
            Errors = result.Errors.ToList(),
            Warnings = result.Warnings.ToList(),
            Tier = ValidationTier.Structural,
            ValidationMethod = "Structural (Regex + Rules)"
        });
    }
}

