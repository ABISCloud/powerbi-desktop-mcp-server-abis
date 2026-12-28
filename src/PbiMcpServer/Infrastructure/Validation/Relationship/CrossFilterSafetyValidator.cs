using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validates cross-filter direction safety to prevent circular filters and ambiguous paths
/// Bidirectional relationships are the #1 cause of circular filters and non-deterministic results
/// </summary>
public sealed class CrossFilterSafetyValidator : IRelationshipValidator
{
    public void Validate(RelationshipValidationContext context)
    {
        // Only validate if cross-filter direction is "Both" (bidirectional)
        if (context.CrossFilterDirection != "Both")
            return; // Single direction is safe

        // Check for potential filter cycles
        var wouldCreateCycle = WouldCreateFilterCycle(context);
        if (wouldCreateCycle)
        {
            var suggestions = new List<string>
            {
                "Bidirectional relationship ('Both' cross-filter direction) would create a filter cycle",
                "Filter cycles cause:",
                "  - Non-deterministic filter propagation",
                "  - Ambiguous filter paths",
                "  - Performance degradation",
                "  - Silent incorrect results in measures",
                "Consider:",
                "  - Using 'Single' cross-filter direction instead",
                "  - Restructuring the model to avoid cycles",
                "  - Using USERELATIONSHIP() in measures to control filter direction"
            };

            throw new RelationshipValidationException(
                $"Bidirectional relationship between '{context.FromTableName}' and '{context.ToTableName}' would create a filter cycle. " +
                $"This can cause ambiguous filter propagation and incorrect results.",
                suggestions,
                "FilterCycle");
        }

        // Check for ambiguous paths (multiple routes between same tables)
        var ambiguousPaths = FindAmbiguousPaths(context);
        if (ambiguousPaths.Count > 0)
        {
            var pathDescriptions = string.Join("; ", ambiguousPaths.Take(3).Select(p => string.Join(" → ", p)));
            var suggestions = new List<string>
            {
                $"Bidirectional relationship would create {ambiguousPaths.Count} ambiguous filter path(s)",
                $"Example paths: {pathDescriptions}",
                "Ambiguous paths cause:",
                "  - Unpredictable filter behavior",
                "  - Difficulty debugging measures",
                "  - Performance issues",
                "Consider:",
                "  - Using 'Single' cross-filter direction",
                "  - Deactivating other relationships in the path",
                "  - Using USERELATIONSHIP() to explicitly control filter direction"
            };

            // Warn but don't block - ambiguous paths are allowed but problematic
            throw new RelationshipValidationException(
                $"Bidirectional relationship would create {ambiguousPaths.Count} ambiguous filter path(s) between '{context.FromTableName}' and '{context.ToTableName}'. " +
                $"This increases model complexity and may cause unpredictable filter behavior.",
                suggestions,
                "AmbiguousFilterPath");
        }
    }

    private bool WouldCreateFilterCycle(RelationshipValidationContext context)
    {
        // Simple cycle detection: check if there's already a path from ToTable back to FromTable
        // This is a simplified check - full cycle detection would require graph traversal
        var visited = new HashSet<Table>();
        return HasPath(context.Model, context.ToTable, context.FromTable, visited, context);
    }

    private bool HasPath(Model model, Table from, Table target, HashSet<Table> visited, RelationshipValidationContext excludeContext)
    {
        if (from == target)
            return true;

        if (visited.Contains(from))
            return false;

        visited.Add(from);

        // Check all bidirectional relationships from 'from' table
        var relationships = model.Relationships
            .Cast<SingleColumnRelationship>()
            .Where(r =>
                r.IsActive &&
                (GetCrossFilterDirection(r) == "Both") &&
                ((r.FromTable == from && r.ToTable != target) || (r.ToTable == from && r.FromTable != target)));

        foreach (var rel in relationships)
        {
            var nextTable = rel.FromTable == from ? rel.ToTable : rel.FromTable;
            if (HasPath(model, nextTable, target, new HashSet<Table>(visited), excludeContext))
                return true;
        }

        return false;
    }

    private List<List<string>> FindAmbiguousPaths(RelationshipValidationContext context)
    {
        var paths = new List<List<string>>();
        var visited = new HashSet<(Table, Table)>();

        // Find all paths from FromTable to ToTable (excluding the new relationship)
        FindAllPaths(context.Model, context.FromTable, context.ToTable, new List<string> { context.FromTableName }, paths, visited, context);

        // If there are multiple paths, they're ambiguous
        return paths.Where(p => p.Count > 2).ToList(); // Only paths with intermediate tables
    }

    private void FindAllPaths(Model model, Table current, Table target, List<string> currentPath, List<List<string>> allPaths, HashSet<(Table, Table)> visited, RelationshipValidationContext excludeContext)
    {
        if (current == target)
        {
            if (currentPath.Count > 2) // Only paths with intermediate tables
                allPaths.Add(new List<string>(currentPath));
            return;
        }

        if (currentPath.Count > 10) // Prevent infinite loops
            return;

        var relationships = model.Relationships
            .Cast<SingleColumnRelationship>()
            .Where(r =>
                r.IsActive &&
                ((r.FromTable == current && r.ToTable != current) || (r.ToTable == current && r.FromTable != current)));

        foreach (var rel in relationships)
        {
            var nextTable = rel.FromTable == current ? rel.ToTable : rel.FromTable;
            var nextTableName = nextTable.Name;
            var edge = (current, nextTable);

            if (visited.Contains(edge))
                continue;

            visited.Add(edge);
            currentPath.Add(nextTableName);
            FindAllPaths(model, nextTable, target, currentPath, allPaths, visited, excludeContext);
            currentPath.RemoveAt(currentPath.Count - 1);
            visited.Remove(edge);
        }
    }

    private string GetCrossFilterDirection(SingleColumnRelationship relationship)
    {
        try
        {
            var prop = relationship.GetType().GetProperty("CrossFilterDirection");
            if (prop != null)
            {
                var value = prop.GetValue(relationship);
                return value?.ToString() ?? "Single";
            }
        }
        catch
        {
            // Default to Single if we can't determine
        }
        return "Single";
    }
}

