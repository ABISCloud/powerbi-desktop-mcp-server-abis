namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validation pipeline for relationship creation
/// Executes all validators in sequence, stopping at first failure
/// </summary>
public class RelationshipValidationPipeline
{
    private readonly List<IRelationshipValidator> _validators;

    public RelationshipValidationPipeline()
    {
        // Order matters - organized by engine safety → structural → semantic correctness → modeling quality
        // 1. Engine safety (must be first - ensures tables have meaningful columns)
        // 2. Structural validation (columns exist, data types compatible)
        // 3. Conflict prevention (existing relationships, duplicates)
        // 4. Semantic correctness (storage modes, calculated tables, filter safety)
        _validators = new List<IRelationshipValidator>
        {
            // Engine safety - must be first
            new TableRefreshValidator(),
            
            // Structural validation
            new ColumnExistenceValidator(),
            new RowNumberColumnValidator(),
            new DataTypeCompatibilityValidator(),
            
            // Conflict prevention
            new ExistingRelationshipConflictValidator(),
            
            // Semantic correctness and safety
            new StorageModeCompatibilityValidator(),
            new CalculatedTableStabilityValidator(),
            new CrossFilterSafetyValidator()
        };
    }

    /// <summary>
    /// Validates a relationship context using all registered validators
    /// </summary>
    /// <param name="context">The relationship validation context</param>
    /// <exception cref="RelationshipValidationException">Thrown when any validator fails</exception>
    public void Validate(RelationshipValidationContext context)
    {
        foreach (var validator in _validators)
        {
            validator.Validate(context);
        }
    }

    /// <summary>
    /// Adds a custom validator to the pipeline
    /// </summary>
    public void AddValidator(IRelationshipValidator validator)
    {
        _validators.Add(validator);
    }
}

























