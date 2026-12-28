using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validates that no conflicting relationships already exist between the same table/column pairs
/// </summary>
public sealed class ExistingRelationshipConflictValidator : IRelationshipValidator
{
    public void Validate(RelationshipValidationContext context)
    {
        // Check for exact duplicate (same table/column pairs)
        var exactDuplicate = context.Model.Relationships
            .Cast<SingleColumnRelationship>()
            .FirstOrDefault(r =>
                r.FromTable == context.FromTable &&
                r.FromColumn == context.FromColumn &&
                r.ToTable == context.ToTable &&
                r.ToColumn == context.ToColumn);

        if (exactDuplicate != null)
        {
            var suggestions = new List<string>
            {
                $"A relationship already exists between '{context.FromTableName}'['{context.FromColumnName}'] and '{context.ToTableName}'['{context.ToColumnName}']",
                $"Existing relationship name: {exactDuplicate.Name}",
                $"Existing relationship is {(exactDuplicate.IsActive ? "active" : "inactive")}",
                "If you need to modify this relationship, use 'relationship_update' instead",
                "If you need to replace it, delete the existing relationship first using 'relationship_delete'"
            };

            throw new RelationshipValidationException(
                $"Relationship already exists: {exactDuplicate.Name}. Cannot create duplicate relationship.",
                suggestions,
                "DuplicateRelationship");
        }

        // Check for active relationship conflicts (same table pair, different columns)
        // Only block if trying to create another active relationship between same tables
        if (context.IsActive)
        {
            var conflictingActive = context.Model.Relationships
                .Cast<SingleColumnRelationship>()
                .Where(r =>
                    r.IsActive &&
                    ((r.FromTable == context.FromTable && r.ToTable == context.ToTable) ||
                     (r.FromTable == context.ToTable && r.ToTable == context.FromTable)))
                .ToList();

            if (conflictingActive.Count > 0)
            {
                var conflictNames = string.Join(", ", conflictingActive.Select(r => r.Name));
                var suggestions = new List<string>
                {
                    $"There are {conflictingActive.Count} active relationship(s) already connecting '{context.FromTableName}' and '{context.ToTableName}'",
                    $"Existing active relationship(s): {conflictNames}",
                    "Power BI allows only one active relationship between two tables at a time",
                    "Consider:",
                    "  - Creating this relationship as inactive (set isActive=false)",
                    "  - Deactivating existing relationship(s) first",
                    "  - Using USERELATIONSHIP() in measures to switch between relationships"
                };

                // This is a warning, not a hard block - Power BI allows multiple relationships, just only one active
                // But we'll treat it as an error to prevent confusion
                throw new RelationshipValidationException(
                    $"Cannot create active relationship: {conflictingActive.Count} active relationship(s) already exist between '{context.FromTableName}' and '{context.ToTableName}'. " +
                    $"Only one active relationship is allowed between two tables.",
                    suggestions,
                    "ActiveRelationshipConflict");
            }
        }
    }
}

