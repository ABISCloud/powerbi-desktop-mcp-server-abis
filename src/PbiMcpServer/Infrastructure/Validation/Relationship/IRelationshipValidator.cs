namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validator interface for relationship validation rules
/// Each validator checks a specific aspect of relationship validity
/// </summary>
public interface IRelationshipValidator
{
    /// <summary>
    /// Validates a relationship context and throws if validation fails
    /// </summary>
    /// <param name="context">The relationship validation context</param>
    /// <exception cref="RelationshipValidationException">Thrown when validation fails</exception>
    void Validate(RelationshipValidationContext context);
}

