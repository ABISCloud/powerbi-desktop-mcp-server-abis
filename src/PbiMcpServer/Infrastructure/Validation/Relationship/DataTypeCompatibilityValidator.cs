using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Infrastructure.Validation.Relationship;

/// <summary>
/// Validates that relationship columns have compatible data types
/// </summary>
public sealed class DataTypeCompatibilityValidator : IRelationshipValidator
{
    public void Validate(RelationshipValidationContext context)
    {
        var fromType = context.FromColumn.DataType;
        var toType = context.ToColumn.DataType;

        // Power BI allows relationships between compatible types
        // Exact match is always valid
        if (fromType == toType)
            return;

        // Check for compatible type pairs
        var compatibleTypes = new[]
        {
            (DataType.Int64, DataType.Int64),
            (DataType.String, DataType.String),
            (DataType.DateTime, DataType.DateTime),
            (DataType.Decimal, DataType.Decimal),
            (DataType.Double, DataType.Double)
        };

        var isCompatible = compatibleTypes.Any(pair =>
            (pair.Item1 == fromType && pair.Item2 == toType) ||
            (pair.Item2 == fromType && pair.Item1 == toType));

        if (!isCompatible)
        {
            var suggestions = new List<string>
            {
                $"Ensure both columns have the same data type (from: {fromType}, to: {toType})",
                "Create a calculated column to convert data types if needed",
                "Use VALUE() or FORMAT() functions in DAX to convert types",
                $"Consider using a different column pair with matching data types"
            };

            throw new RelationshipValidationException(
                $"Data type mismatch: '{context.FromTableName}'['{context.FromColumnName}'] is {fromType}, " +
                $"but '{context.ToTableName}'['{context.ToColumnName}'] is {toType}. " +
                $"Relationship columns must have compatible data types.",
                suggestions,
                "DataTypeMismatch");
        }
    }
}





















































































