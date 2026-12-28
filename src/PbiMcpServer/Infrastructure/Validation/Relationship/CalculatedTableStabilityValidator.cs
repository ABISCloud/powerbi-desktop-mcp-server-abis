using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validates stability of calculated tables used in relationships
/// Relationships involving calculated tables are fragile - schema can change on recalculation
/// </summary>
public sealed class CalculatedTableStabilityValidator : IRelationshipValidator
{
    public void Validate(RelationshipValidationContext context)
    {
        var fromIsCalculated = IsCalculatedTable(context.FromTable);
        var toIsCalculated = IsCalculatedTable(context.ToTable);

        if (!fromIsCalculated && !toIsCalculated)
            return; // Both are regular tables - no stability concerns

        var suggestions = new List<string>();

        if (fromIsCalculated)
        {
            suggestions.Add($"From table '{context.FromTableName}' is a calculated table");
            suggestions.Add("Calculated tables can change schema on recalculation");
            suggestions.Add($"Ensure column '{context.FromColumnName}' is stable and deterministic");
        }

        if (toIsCalculated)
        {
            suggestions.Add($"To table '{context.ToTableName}' is a calculated table");
            suggestions.Add("Calculated tables can change schema on recalculation");
            suggestions.Add($"Ensure column '{context.ToColumnName}' is stable and deterministic");
        }

        suggestions.Add("Best practices for calculated table relationships:");
        suggestions.Add("  - Use deterministic DAX expressions");
        suggestions.Add("  - Avoid dependencies on volatile data sources");
        suggestions.Add("  - Consider using regular tables for relationship keys when possible");

        // Warn but don't block - calculated table relationships are valid, just fragile
        throw new RelationshipValidationException(
            $"Relationship involves calculated table(s). " +
            $"{(fromIsCalculated ? $"'{context.FromTableName}'" : "")}" +
            $"{(fromIsCalculated && toIsCalculated ? " and " : "")}" +
            $"{(toIsCalculated ? $"'{context.ToTableName}'" : "")} " +
            $"{(fromIsCalculated && toIsCalculated ? "are" : "is")} calculated. " +
            $"Schema may change on recalculation.",
            suggestions,
            "CalculatedTableStability");
    }

    private bool IsCalculatedTable(Table table)
    {
        try
        {
            // Check if table has calculated partition source
            var partitions = table.Partitions.Cast<Partition>();
            if (!partitions.Any())
                return true; // No partitions likely means calculated table

            // If all partitions have CalculatedPartitionSource, it's a calculated table
            return partitions.All(p => p.Source is CalculatedPartitionSource);
        }
        catch
        {
            // If we can't determine, assume it's not calculated to avoid false positives
            return false;
        }
    }
}

