using PbiMcpServer.Infrastructure.Validation;

namespace PbiMcpServer.Infrastructure.Validation.Tiered;

/// <summary>
/// Orchestrates multi-tier validation by chaining validators in order.
/// 
/// Validation flow:
/// 1. Tier 0 (Structural) - Always runs first, fast checks
/// 2. Tier 1 (Authoritative) - Runs if available and requested, model-bound
/// 3. Tier 2 (OfflineParser) - Future: Optional parser libraries
/// 
/// Stops at first tier that reports errors, unless explicitly configured to continue.
/// </summary>
public class ValidationOrchestrator
{
    private readonly List<IExpressionValidator> _validators;

    public ValidationOrchestrator()
    {
        // Register available validators
        _validators = new List<IExpressionValidator>
        {
            new StructuralDaxValidator(),
            new StructuralMValidator(),
            new AuthoritativeDaxValidator()
            // Future: Add Tier 2 validators here when implemented
        };
    }

    /// <summary>
    /// Validates an expression using the appropriate tier(s).
    /// 
    /// By default:
    /// - Always runs Tier 0 (Structural)
    /// - Runs Tier 1 (Authoritative) if model is available and useAuthoritative=true
    /// - Stops at first tier with errors
    /// </summary>
    /// <param name="context">Validation context</param>
    /// <param name="useAuthoritative">Whether to use Tier 1 (Authoritative) validation if available</param>
    /// <param name="stopOnFirstError">Whether to stop validation at first error (default: true)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Validation result from highest tier that ran</returns>
    public async Task<ExpressionValidationResult> ValidateAsync(
        ExpressionContext context,
        bool useAuthoritative = true,
        bool stopOnFirstError = true,
        CancellationToken cancellationToken = default)
    {
        ExpressionValidationResult? lastResult = null;

        // Always run Tier 0 (Structural) first
        var structuralValidator = _validators.FirstOrDefault(v => 
            v.Tier == ValidationTier.Structural && 
            v.SupportedLanguage == context.Language &&
            v.IsAvailable(context));

        if (structuralValidator == null)
        {
            throw new InvalidOperationException(
                $"No structural validator available for {context.Language} expressions");
        }

        var structuralResult = await structuralValidator.ValidateAsync(context, cancellationToken);
        lastResult = structuralResult;

        // Stop if structural validation failed and stopOnFirstError is true
        if (!structuralResult.IsValid && stopOnFirstError)
        {
            return structuralResult;
        }

        // Run Tier 1 (Authoritative) if requested and available
        if (useAuthoritative && context.Language == ExpressionLanguage.DAX)
        {
            var authoritativeValidator = _validators.FirstOrDefault(v =>
                v.Tier == ValidationTier.Authoritative &&
                v.SupportedLanguage == ExpressionLanguage.DAX &&
                v.IsAvailable(context));

            if (authoritativeValidator != null)
            {
                var authoritativeResult = await authoritativeValidator.ValidateAsync(context, cancellationToken);
                lastResult = authoritativeResult;

                // Stop if authoritative validation failed and stopOnFirstError is true
                if (!authoritativeResult.IsValid && stopOnFirstError)
                {
                    return authoritativeResult;
                }

                // Merge warnings from structural tier into authoritative result
                if (structuralResult.Warnings.Any())
                {
                    var mergedWarnings = new List<string>(authoritativeResult.Warnings);
                    mergedWarnings.AddRange(structuralResult.Warnings);
                    return new ExpressionValidationResult
                    {
                        IsValid = authoritativeResult.IsValid,
                        Errors = authoritativeResult.Errors,
                        Warnings = mergedWarnings,
                        Tier = authoritativeResult.Tier,
                        ValidationMethod = authoritativeResult.ValidationMethod
                    };
                }
            }
        }

        // Future: Run Tier 2 (OfflineParser) if available and requested
        // (Not implemented yet - reserved for future)

        return lastResult ?? structuralResult;
    }

    /// <summary>
    /// Gets available validators for a given context
    /// </summary>
    public IEnumerable<IExpressionValidator> GetAvailableValidators(ExpressionContext context)
    {
        return _validators.Where(v => 
            v.SupportedLanguage == context.Language && 
            v.IsAvailable(context));
    }

    /// <summary>
    /// Gets the highest available tier for a given context
    /// </summary>
    public ValidationTier GetHighestAvailableTier(ExpressionContext context)
    {
        var available = GetAvailableValidators(context);
        if (!available.Any())
            return ValidationTier.Structural;

        return available.Max(v => v.Tier);
    }
}

