using PbiMcpServer.Infrastructure.Validation;
using Xunit;

namespace PbiMcpServer.Tests.Infrastructure.Validation;

/// <summary>
/// Unit tests for DatatableCurrencyValidator - validates that DATATABLE expressions with CURRENCY type are blocked
/// </summary>
public class DatatableCurrencyValidatorTests
{
    private readonly DatatableCurrencyValidator _validator;

    public DatatableCurrencyValidatorTests()
    {
        _validator = new DatatableCurrencyValidator();
    }

    [Fact(Timeout = 5000)]
    public void Validate_EmptyExpression_ShouldPass()
    {
        // Arrange
        var expression = "";

        // Act
        var result = _validator.Validate(expression);

        // Assert
        Assert.True(result.IsValid);
        Assert.Null(result.ErrorCode);
        Assert.Null(result.Message);
    }

    [Fact(Timeout = 5000)]
    public void Validate_NullExpression_ShouldPass()
    {
        // Arrange
        string? expression = null;

        // Act
        var result = _validator.Validate(expression!);

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact(Timeout = 5000)]
    public void Validate_NonDatatableExpression_ShouldPass()
    {
        // Arrange
        var expression = "EVALUATE ADDCOLUMNS(CALENDAR(DATE(2024,1,1), DATE(2024,12,31)), \"Amount\", 100.00)";

        // Act
        var result = _validator.Validate(expression);

        // Assert
        Assert.True(result.IsValid);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithDouble_ShouldPass()
    {
        // Arrange
        var expression = "DATATABLE(\"ProductID\", INTEGER, \"ProductName\", STRING, \"UnitPrice\", DOUBLE, {{10, \"Widget A\", 50.00}})";

        // Act
        var result = _validator.Validate(expression);

        // Assert
        Assert.True(result.IsValid);
        Assert.Null(result.ErrorCode);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithCurrency_SmallSet_ShouldAllowWithWarning()
    {
        // Arrange - Small data set (1 row <= 20) should be allowed with warning
        var expression = "DATATABLE(\"ProductID\", INTEGER, \"ProductName\", STRING, \"UnitPrice\", CURRENCY, {{10, \"Widget A\", 50.00}})";

        // Act
        var result = _validator.Validate(expression);

        // Assert - Small sets are allowed but warned
        Assert.True(result.IsValid); // Allowed for small sets
        Assert.Equal("DATATABLE_CURRENCY_WARNING", result.ErrorCode);
        Assert.NotNull(result.Message);
        Assert.Contains("WARNING", result.Message);
        Assert.Contains("CURRENCY", result.Message);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithCurrency_Lowercase_SmallSet_ShouldAllowWithWarning()
    {
        // Arrange - Small data set (1 row <= 20) should be allowed with warning
        var expression = "datatable(\"Amount\", currency, {{100.00}})";

        // Act
        var result = _validator.Validate(expression);

        // Assert - Small sets are allowed but warned
        Assert.True(result.IsValid);
        Assert.Equal("DATATABLE_CURRENCY_WARNING", result.ErrorCode);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithCurrency_MixedCase_SmallSet_ShouldAllowWithWarning()
    {
        // Arrange - Small data set (1 row <= 20) should be allowed with warning
        var expression = "DataTable(\"Amount\", Currency, {{100.00}})";

        // Act
        var result = _validator.Validate(expression);

        // Assert - Small sets are allowed but warned
        Assert.True(result.IsValid);
        Assert.Equal("DATATABLE_CURRENCY_WARNING", result.ErrorCode);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithCurrency_ShouldProvideSuggestion()
    {
        // Arrange - Small data set (1 row <= 20) should be allowed with warning
        var expression = "DATATABLE(\"ProductID\", INTEGER, \"UnitPrice\", CURRENCY, {{10, 50.00}})";

        // Act
        var result = _validator.Validate(expression);

        // Assert - Small sets are allowed but warned, and suggestion is provided
        Assert.True(result.IsValid); // Allowed for small sets
        Assert.Equal("DATATABLE_CURRENCY_WARNING", result.ErrorCode);
        Assert.NotNull(result.Suggestion);
        Assert.Contains("DOUBLE", result.Suggestion);
        Assert.DoesNotContain("CURRENCY", result.Suggestion);
        Assert.Equal(expression.Replace("CURRENCY", "DOUBLE", StringComparison.OrdinalIgnoreCase), result.Suggestion);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithCurrency_MultipleOccurrences_SmallSet_ShouldAllowWithWarning()
    {
        // Arrange - Small data set (1 row <= 20) should be allowed with warning
        var expression = "DATATABLE(\"Price1\", CURRENCY, \"Price2\", CURRENCY, {{100.00, 200.00}})";

        // Act
        var result = _validator.Validate(expression);

        // Assert - Small sets are allowed but warned, and suggestion replaces all CURRENCY
        Assert.True(result.IsValid); // Allowed for small sets
        Assert.Equal("DATATABLE_CURRENCY_WARNING", result.ErrorCode);
        Assert.NotNull(result.Suggestion);
        // Both CURRENCY should be replaced
        Assert.DoesNotContain("CURRENCY", result.Suggestion, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("DOUBLE", result.Suggestion);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithCurrency_ComplexExpression_SmallSet_ShouldAllowWithWarning()
    {
        // Arrange - Small data set (1 row <= 20) should be allowed with warning
        var expression = @"DATATABLE(
    ""SalesID"", INTEGER,
    ""CustomerID"", INTEGER,
    ""ProductID"", INTEGER,
    ""Amount"", CURRENCY,
    ""Quantity"", INTEGER,
    ""SalesDate"", DATETIME,
    ""ShipDate"", DATETIME,
    {{1, 100, 10, 250.00, 5, DATE(2024,1,15), DATE(2024,1,20)}}
)";

        // Act
        var result = _validator.Validate(expression);

        // Assert - Small sets are allowed but warned
        Assert.True(result.IsValid); // Allowed for small sets
        Assert.Equal("DATATABLE_CURRENCY_WARNING", result.ErrorCode);
        Assert.NotNull(result.Message);
        Assert.Contains("WARNING", result.Message);
        Assert.Contains("CURRENCY", result.Message);
        Assert.NotNull(result.Suggestion);
        Assert.Contains("DOUBLE", result.Suggestion);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithCurrency_LargeDataSet_ShouldFail()
    {
        // Arrange - Large data set (> 20 rows) should be blocked
        var expression = @"DATATABLE(
    ""SalesID"", INTEGER,
    ""CustomerID"", INTEGER,
    ""ProductID"", INTEGER,
    ""Amount"", CURRENCY,
    ""Quantity"", INTEGER,
    {{1, 100, 10, 250.00, 5}, {2, 100, 11, 450.00, 3}, {3, 101, 10, 320.00, 4}, {4, 102, 12, 180.00, 2}, {5, 100, 10, 520.00, 6},
    {6, 101, 11, 300.00, 2}, {7, 102, 10, 400.00, 4}, {8, 100, 12, 200.00, 1}, {9, 101, 10, 350.00, 3}, {10, 102, 11, 280.00, 2},
    {11, 100, 10, 500.00, 5}, {12, 101, 12, 150.00, 1}, {13, 102, 10, 420.00, 4}, {14, 100, 11, 310.00, 3}, {15, 101, 10, 290.00, 2},
    {16, 102, 12, 380.00, 3}, {17, 100, 10, 460.00, 4}, {18, 101, 11, 270.00, 2}, {19, 102, 10, 330.00, 3}, {20, 100, 12, 240.00, 2},
    {21, 101, 10, 390.00, 4}}
)";

        // Act
        var result = _validator.Validate(expression);

        // Assert - Large sets are blocked
        Assert.False(result.IsValid);
        Assert.Equal("DATATABLE_CURRENCY_BLOCKED_LARGE", result.ErrorCode);
        Assert.NotNull(result.Message);
        Assert.Contains("blocked for large data sets", result.Message);
        Assert.NotNull(result.Suggestion);
        Assert.Contains("DOUBLE", result.Suggestion);
    }

    [Fact(Timeout = 5000)]
    public void Validate_DatatableWithCurrency_ShouldPreserveOriginalExpression()
    {
        // Arrange - Small data set (1 row <= 20) should be allowed with warning
        var expression = "DATATABLE(\"Amount\", CURRENCY, {{100.00}})";

        // Act
        var result = _validator.Validate(expression);

        // Assert - Small sets are allowed but warned, and original expression is preserved
        Assert.True(result.IsValid); // Allowed for small sets
        Assert.Equal("DATATABLE_CURRENCY_WARNING", result.ErrorCode);
        Assert.Equal(expression, result.OriginalExpression);
    }
}

