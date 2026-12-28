namespace PbiMcpServer.Infrastructure.Validation;

/// <summary>
/// Validates relationship-related operations
/// </summary>
public class RelationshipValidator : IInputValidator
{
    public void ValidateTableName(string tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("Table name cannot be empty");
    }

    public void ValidateColumnName(string columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName))
            throw new ArgumentException("Column name cannot be empty");
    }

    public void ValidateCardinality(string cardinality)
    {
        var validCardinalities = new[] { "OneToOne", "OneToMany", "ManyToOne", "ManyToMany" };
        if (!validCardinalities.Contains(cardinality, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"Invalid cardinality: {cardinality}. Must be one of: {string.Join(", ", validCardinalities)}");
    }

    public void ValidateCrossFilterDirection(string direction)
    {
        var validDirections = new[] { "Single", "Both" };
        if (!validDirections.Contains(direction, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"Invalid cross-filter direction: {direction}. Must be 'Single' or 'Both'");
    }

    public void ValidateRelationship(string fromTable, string fromColumn, string toTable, string toColumn)
    {
        ValidateTableName(fromTable);
        ValidateTableName(toTable);
        ValidateColumnName(fromColumn);
        ValidateColumnName(toColumn);
        
        if (fromTable == toTable && fromColumn == toColumn)
            throw new ArgumentException("Cannot create relationship from a column to itself");
    }
}

