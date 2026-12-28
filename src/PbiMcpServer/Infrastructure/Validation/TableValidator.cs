namespace PbiMcpServer.Infrastructure.Validation;

/// <summary>
/// Validates table-related operations
/// </summary>
public class TableValidator : IInputValidator
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Model", "Database", "Server", "Table", "Column", "Measure"
    };

    public void ValidateTableName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Table name cannot be empty");

        if (ReservedNames.Contains(name))
            throw new ArgumentException($"'{name}' is a reserved name and cannot be used");

        // Power BI table name rules
        if (name.Length > 100)
            throw new ArgumentException("Table name cannot exceed 100 characters");

        // Check for invalid characters
        if (name.Contains('[') || name.Contains(']'))
            throw new ArgumentException("Table name cannot contain brackets");

        // Check for leading/trailing spaces
        if (name != name.Trim())
            throw new ArgumentException("Table name cannot have leading or trailing spaces");
    }
}





























































































