using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validates that relationship columns are not row number columns
/// Row number columns are system-generated hidden key columns that Power BI Desktop
/// does not allow in relationships because they are ephemeral (can change on refresh)
/// </summary>
public sealed class RowNumberColumnValidator : IRelationshipValidator
{
    public void Validate(RelationshipValidationContext context)
    {
        // Validate fromColumn
        ValidateColumn(context.FromColumn, context.FromTableName, context.FromColumnName, "fromColumn");

        // Validate toColumn
        ValidateColumn(context.ToColumn, context.ToTableName, context.ToColumnName, "toColumn");
    }

    private void ValidateColumn(Column column, string tableName, string columnName, string parameterName)
    {
        // Row number columns are typically:
        // 1. Hidden key columns (IsHidden = true && IsKey = true)
        // 2. Have names starting with "RowNumber-"
        bool isRowNumberColumn =
            (column.IsHidden && column.IsKey) ||
            column.Name.StartsWith("RowNumber-", StringComparison.OrdinalIgnoreCase);

        if (!isRowNumberColumn)
            return;

        // Get alternative columns from the same table with intelligent prioritization
        var allColumns = column.Table.Columns
            .Cast<Column>()
            .Where(c =>
                c != column &&
                !c.IsHidden &&
                !c.Name.StartsWith("RowNumber-", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // Prioritize columns that:
        // 1. Have matching data type (for compatibility)
        // 2. Are key columns (likely business keys)
        // 3. Have common key naming patterns (ID, Key, Code)
        var matchingTypeColumns = allColumns
            .Where(c => c.DataType == column.DataType)
            .OrderByDescending(c => c.IsKey) // Key columns first
            .ThenByDescending(c =>
                c.Name.EndsWith("ID", StringComparison.OrdinalIgnoreCase) ||
                c.Name.EndsWith("Key", StringComparison.OrdinalIgnoreCase) ||
                c.Name.EndsWith("Code", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Name)
            .Take(5)
            .ToList();

        // If no matching type, suggest any visible non-row-number columns
        var fallbackColumns = allColumns
            .OrderByDescending(c => c.IsKey)
            .ThenByDescending(c =>
                c.Name.EndsWith("ID", StringComparison.OrdinalIgnoreCase) ||
                c.Name.EndsWith("Key", StringComparison.OrdinalIgnoreCase) ||
                c.Name.EndsWith("Code", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Name)
            .Take(5)
            .ToList();

        var alternativeColumns = matchingTypeColumns.Count > 0 ? matchingTypeColumns : fallbackColumns;

        // Check if table has existing relationships to see what columns are typically used
        var model = column.Table.Model;
        var existingRelationshipColumns = model.Relationships
            .Cast<SingleColumnRelationship>()
            .Where(r => r.FromTable == column.Table || r.ToTable == column.Table)
            .Select(r => r.FromTable == column.Table ? r.FromColumn?.Name : r.ToColumn?.Name)
            .Where(name => !string.IsNullOrEmpty(name))
            .Distinct()
            .ToList();

        // Prioritize columns that are already used in relationships
        var suggestedColumns = alternativeColumns
            .OrderByDescending(col => existingRelationshipColumns.Contains(col))
            .ToList();

        var suggestions = new List<string>();
        
        if (suggestedColumns.Count > 0)
        {
            suggestions.Add($"Use one of these alternative columns from '{tableName}': {string.Join(", ", suggestedColumns)}");
        }
        else
        {
            suggestions.Add($"Use a different column from '{tableName}' that is not a row number column");
        }

        if (existingRelationshipColumns.Count > 0)
        {
            suggestions.Add($"This table already uses these columns in relationships: {string.Join(", ", existingRelationshipColumns.Take(3))}");
        }

        suggestions.Add("Row number columns are system-generated and unstable across refreshes - use a stable business key instead");

        throw new RelationshipValidationException(
            $"Cannot create relationship using row number column '{columnName}' in table '{tableName}'. " +
            $"Power BI Desktop does not allow relationships to point to columns of type 'row number'. " +
            $"Row number columns are system-generated hidden key columns (ephemeral identifiers that can change on refresh) " +
            $"and cannot be used in relationships. Use a stable business key column instead.",
            suggestions,
            "RowNumberColumnNotAllowed");
    }
}





















































































