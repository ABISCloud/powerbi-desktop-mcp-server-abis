using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validates that tables have been refreshed and contain meaningful columns before relationship creation.
/// Tables that haven't been refreshed may only have RowNumber columns or no columns at all.
/// This validator ensures tables are ready for relationship creation by checking for meaningful columns.
/// </summary>
public sealed class TableRefreshValidator : IRelationshipValidator
{
    public void Validate(RelationshipValidationContext context)
    {
        // Check fromTable
        ValidateTable(context.FromTable, context.FromTableName, "fromTable");

        // Check toTable
        ValidateTable(context.ToTable, context.ToTableName, "toTable");
    }

    private void ValidateTable(Table table, string tableName, string parameterName)
    {
        var allColumns = table.Columns.Cast<Column>().ToList();

        // If table has no columns, it definitely needs refreshing
        if (allColumns.Count == 0)
        {
            var suggestions = new List<string>
            {
                $"Table '{tableName}' has no columns and needs to be refreshed",
                $"Refresh table '{tableName}' using the table_refresh tool before creating relationships",
                $"After refreshing, use list_columns tool to verify columns are available"
            };

            throw new RelationshipValidationException(
                $"Table '{tableName}' has no columns. Tables must be refreshed before creating relationships.",
                suggestions,
                "TableNeedsRefresh");
        }

        // Check if table only has RowNumber columns (indicates table hasn't been refreshed with actual data)
        var meaningfulColumns = allColumns
            .Where(c => !c.Name.StartsWith("RowNumber-", StringComparison.OrdinalIgnoreCase))
            .ToList();

        // If all columns are RowNumber columns, table needs refresh
        if (meaningfulColumns.Count == 0 && allColumns.Count > 0)
        {
            var rowNumberColumns = allColumns
                .Where(c => c.Name.StartsWith("RowNumber-", StringComparison.OrdinalIgnoreCase))
                .Select(c => c.Name)
                .Take(3)
                .ToList();

            var suggestions = new List<string>
            {
                $"Table '{tableName}' only contains RowNumber columns (system-generated): {string.Join(", ", rowNumberColumns)}",
                $"Table '{tableName}' needs to be refreshed to load actual data columns",
                $"Refresh table '{tableName}' using the table_refresh tool before creating relationships",
                $"After refreshing, use list_columns tool to see all available columns in '{tableName}'"
            };

            throw new RelationshipValidationException(
                $"Table '{tableName}' only contains RowNumber columns and needs to be refreshed. " +
                $"Tables must be refreshed before creating relationships to ensure all data columns are available.",
                suggestions,
                "TableNeedsRefresh");
        }

        // Table has meaningful columns - validation passes
    }
}

