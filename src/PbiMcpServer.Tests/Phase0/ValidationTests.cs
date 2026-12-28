using PbiMcpServer.Infrastructure.Validation;
using Xunit;

namespace PbiMcpServer.Tests.Phase0;

/// <summary>
/// Unit tests for Phase 0: Validation infrastructure
/// </summary>
public class ValidationTests
{
    #region TableValidator Tests

    [Fact(Timeout = 10000)]
    public void TableValidator_ValidTableName_ShouldNotThrow()
    {
        // Arrange
        var validator = new TableValidator();
        var validName = "SalesData";

        // Act & Assert
        validator.ValidateTableName(validName);
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void TableValidator_EmptyName_ShouldThrow()
    {
        // Arrange
        var validator = new TableValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateTableName(""));
        Assert.Contains("cannot be empty", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void TableValidator_WhitespaceName_ShouldThrow()
    {
        // Arrange
        var validator = new TableValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateTableName("   "));
        Assert.Contains("cannot be empty", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void TableValidator_ReservedName_ShouldThrow()
    {
        // Arrange
        var validator = new TableValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateTableName("Model"));
        Assert.Contains("reserved name", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void TableValidator_TooLongName_ShouldThrow()
    {
        // Arrange
        var validator = new TableValidator();
        var longName = new string('A', 101);

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateTableName(longName));
        Assert.Contains("exceed 100 characters", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void TableValidator_NameWithBrackets_ShouldThrow()
    {
        // Arrange
        var validator = new TableValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateTableName("Table[Name]"));
        Assert.Contains("brackets", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void TableValidator_NameWithLeadingSpaces_ShouldThrow()
    {
        // Arrange
        var validator = new TableValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateTableName(" TableName"));
        Assert.Contains("leading or trailing spaces", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void TableValidator_NameWithTrailingSpaces_ShouldThrow()
    {
        // Arrange
        var validator = new TableValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateTableName("TableName "));
        Assert.Contains("leading or trailing spaces", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void TableValidator_CaseInsensitiveReservedNames_ShouldThrow()
    {
        // Arrange
        var validator = new TableValidator();

        // Act & Assert
        Assert.Throws<ArgumentException>(() => validator.ValidateTableName("model"));
        Assert.Throws<ArgumentException>(() => validator.ValidateTableName("MODEL"));
        Assert.Throws<ArgumentException>(() => validator.ValidateTableName("MoDeL"));
    }

    #endregion

    #region ColumnValidator Tests

    [Fact(Timeout = 10000)]
    public void ColumnValidator_ValidColumnName_ShouldNotThrow()
    {
        // Arrange
        var validator = new ColumnValidator();
        var validName = "ProductName";

        // Act & Assert
        validator.ValidateColumnName(validName);
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void ColumnValidator_EmptyName_ShouldThrow()
    {
        // Arrange
        var validator = new ColumnValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateColumnName(""));
        Assert.Contains("cannot be empty", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void ColumnValidator_ReservedName_ShouldThrow()
    {
        // Arrange
        var validator = new ColumnValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateColumnName("RowNumber"));
        Assert.Contains("reserved name", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void ColumnValidator_TooLongName_ShouldThrow()
    {
        // Arrange
        var validator = new ColumnValidator();
        var longName = new string('A', 101);

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateColumnName(longName));
        Assert.Contains("exceed 100 characters", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void ColumnValidator_NameWithBrackets_ShouldThrow()
    {
        // Arrange
        var validator = new ColumnValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateColumnName("Column[Name]"));
        Assert.Contains("brackets", ex.Message);
    }

    #endregion

    #region MeasureValidator Tests

    [Fact(Timeout = 10000)]
    public void MeasureValidator_ValidMeasureName_ShouldNotThrow()
    {
        // Arrange
        var validator = new MeasureValidator();
        var validName = "TotalSales";

        // Act & Assert
        validator.ValidateMeasureName(validName);
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void MeasureValidator_EmptyName_ShouldThrow()
    {
        // Arrange
        var validator = new MeasureValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateMeasureName(""));
        Assert.Contains("cannot be empty", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void MeasureValidator_TooLongName_ShouldThrow()
    {
        // Arrange
        var validator = new MeasureValidator();
        var longName = new string('A', 101);

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateMeasureName(longName));
        Assert.Contains("exceed 100 characters", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void MeasureValidator_ValidDaxExpression_ShouldNotThrow()
    {
        // Arrange
        var validator = new MeasureValidator();
        var validExpression = "SUM(Sales[Amount])";

        // Act & Assert
        validator.ValidateDaxExpression(validExpression);
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void MeasureValidator_EmptyDaxExpression_ShouldThrow()
    {
        // Arrange
        var validator = new MeasureValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateDaxExpression(""));
        Assert.Contains("cannot be empty", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void MeasureValidator_TooLongDaxExpression_ShouldThrow()
    {
        // Arrange
        var validator = new MeasureValidator();
        var longExpression = new string('A', 10001);

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateDaxExpression(longExpression));
        Assert.Contains("too long", ex.Message);
    }

    #endregion

    #region RelationshipValidator Tests

    [Fact(Timeout = 10000)]
    public void RelationshipValidator_ValidTableName_ShouldNotThrow()
    {
        // Arrange
        var validator = new RelationshipValidator();
        var validName = "Sales";

        // Act & Assert
        validator.ValidateTableName(validName);
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void RelationshipValidator_EmptyTableName_ShouldThrow()
    {
        // Arrange
        var validator = new RelationshipValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateTableName(""));
        Assert.Contains("cannot be empty", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void RelationshipValidator_ValidColumnName_ShouldNotThrow()
    {
        // Arrange
        var validator = new RelationshipValidator();
        var validName = "CustomerID";

        // Act & Assert
        validator.ValidateColumnName(validName);
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void RelationshipValidator_EmptyColumnName_ShouldThrow()
    {
        // Arrange
        var validator = new RelationshipValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateColumnName(""));
        Assert.Contains("cannot be empty", ex.Message);
    }

    [Theory(Timeout = 10000)]
    [InlineData("OneToOne")]
    [InlineData("OneToMany")]
    [InlineData("ManyToOne")]
    [InlineData("ManyToMany")]
    public void RelationshipValidator_ValidCardinality_ShouldNotThrow(string cardinality)
    {
        // Arrange
        var validator = new RelationshipValidator();

        // Act & Assert
        validator.ValidateCardinality(cardinality);
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void RelationshipValidator_InvalidCardinality_ShouldThrow()
    {
        // Arrange
        var validator = new RelationshipValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateCardinality("Invalid"));
        Assert.Contains("Invalid cardinality", ex.Message);
    }

    [Theory(Timeout = 10000)]
    [InlineData("Single")]
    [InlineData("Both")]
    public void RelationshipValidator_ValidCrossFilterDirection_ShouldNotThrow(string direction)
    {
        // Arrange
        var validator = new RelationshipValidator();

        // Act & Assert
        validator.ValidateCrossFilterDirection(direction);
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void RelationshipValidator_InvalidCrossFilterDirection_ShouldThrow()
    {
        // Arrange
        var validator = new RelationshipValidator();

        // Act & Assert
        var ex = Assert.Throws<ArgumentException>(() => validator.ValidateCrossFilterDirection("Invalid"));
        Assert.Contains("Invalid cross-filter direction", ex.Message);
    }

    [Fact(Timeout = 10000)]
    public void RelationshipValidator_CaseInsensitiveCardinality_ShouldWork()
    {
        // Arrange
        var validator = new RelationshipValidator();

        // Act & Assert
        validator.ValidateCardinality("onetomany");
        validator.ValidateCardinality("ONETOMANY");
        validator.ValidateCardinality("OneToMany");
        // Should not throw
    }

    [Fact(Timeout = 10000)]
    public void RelationshipValidator_CaseInsensitiveCrossFilterDirection_ShouldWork()
    {
        // Arrange
        var validator = new RelationshipValidator();

        // Act & Assert
        validator.ValidateCrossFilterDirection("single");
        validator.ValidateCrossFilterDirection("SINGLE");
        validator.ValidateCrossFilterDirection("Single");
        // Should not throw
    }

    #endregion
}















