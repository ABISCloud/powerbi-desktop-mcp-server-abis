using PbiMcpServer.Infrastructure.Validation;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Infrastructure.Validation.Tiered;

/// <summary>
/// Tier 0 (Structural) validator for Power Query M expressions.
/// 
/// Provides fast, deterministic validation with zero side effects.
/// Checks: empty expressions, balanced brackets/parentheses, let/in structure,
/// forbidden patterns (new M partitions), field references.
/// 
/// This is the first tier in the validation chain - always runs before Tier 1.
/// </summary>
public class StructuralMValidator : IExpressionValidator
{
    private readonly MExpressionValidator _mValidator;

    public StructuralMValidator()
    {
        _mValidator = new MExpressionValidator();
    }

    public ValidationTier Tier => ValidationTier.Structural;

    public ExpressionLanguage SupportedLanguage => ExpressionLanguage.M;

    public bool IsAvailable(ExpressionContext context)
    {
        // Tier 0 is always available - no model connection required
        return context.Language == ExpressionLanguage.M && 
               !string.IsNullOrWhiteSpace(context.Expression);
    }

    public Task<ExpressionValidationResult> ValidateAsync(ExpressionContext context, CancellationToken cancellationToken = default)
    {
        if (!IsAvailable(context))
        {
            throw new InvalidOperationException($"StructuralMValidator cannot validate {context.Language} expressions");
        }

        // Use existing regex-based validation (Tier 0)
        var options = new ValidationOptions
        {
            CheckSyntax = true,
            CheckStructure = true,
            CheckFieldReferences = true,
            CheckTypes = true
        };

        var result = _mValidator.Validate(context.Expression, options);

        return Task.FromResult(new ExpressionValidationResult
        {
            IsValid = result.IsValid,
            Errors = result.Errors.Select(e => e.Message).ToList(),
            Warnings = result.Warnings.Select(w => w.Message).ToList(),
            Tier = ValidationTier.Structural,
            ValidationMethod = "Structural (Regex + Rules)"
        });
    }
}

