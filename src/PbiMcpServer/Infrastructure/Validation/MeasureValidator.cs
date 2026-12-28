namespace PbiMcpServer.Infrastructure.Validation;

/// <summary>
/// Validates measure-related operations
/// </summary>
public class MeasureValidator : IInputValidator
{
    public void ValidateMeasureName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Measure name cannot be empty");

        // Power BI measure name rules
        if (name.Length > 100)
            throw new ArgumentException("Measure name cannot exceed 100 characters");

        // Check for invalid characters
        if (name.Contains('[') || name.Contains(']'))
            throw new ArgumentException("Measure name cannot contain brackets");

        // Check for leading/trailing spaces
        if (name != name.Trim())
            throw new ArgumentException("Measure name cannot have leading or trailing spaces");
    }

    public void ValidateDaxExpression(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            throw new ArgumentException("DAX expression cannot be empty");

        // Basic validation - more sophisticated validation can be added later
        if (expression.Length > 10000)
            throw new ArgumentException("DAX expression is too long (max 10000 characters)");
    }
}





























































































