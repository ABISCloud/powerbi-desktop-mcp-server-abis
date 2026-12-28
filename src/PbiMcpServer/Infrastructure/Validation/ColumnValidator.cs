namespace PbiMcpServer.Infrastructure.Validation;

/// <summary>
/// Validates column-related operations
/// </summary>
public class ColumnValidator : IInputValidator
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "RowNumber", "Value", "Name"
    };

    public void ValidateColumnName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Column name cannot be empty");

        if (ReservedNames.Contains(name))
            throw new ArgumentException($"'{name}' is a reserved name and cannot be used");

        // Power BI column name rules
        if (name.Length > 100)
            throw new ArgumentException("Column name cannot exceed 100 characters");

        // Check for invalid characters
        if (name.Contains('[') || name.Contains(']'))
            throw new ArgumentException("Column name cannot contain brackets");

        // Check for leading/trailing spaces
        if (name != name.Trim())
            throw new ArgumentException("Column name cannot have leading or trailing spaces");
    }
}





























































































