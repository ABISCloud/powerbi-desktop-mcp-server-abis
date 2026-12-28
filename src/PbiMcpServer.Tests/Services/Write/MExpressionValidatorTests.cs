using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

/// <summary>
/// Unit tests for MExpressionValidator
/// Tests Power Query M expression validation logic
/// </summary>
public class MExpressionValidatorTests
{
    private readonly MExpressionValidator _validator;

    public MExpressionValidatorTests()
    {
        _validator = new MExpressionValidator();
    }

    #region Valid Expressions

    [Fact(Timeout = 5000)]
    public void Validate_ValidLetInExpression_ShouldPass()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({
        {""A"", 100},
        {""B"", 200}
    }, type table [ID = text, Value = Int64.Type])
in
    Source";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions());

        // Assert
        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.NotNull(result.Structure);
        Assert.True(result.Structure.HasLetIn);
        Assert.True(result.Structure.HasFinalStep);
    }

    [Fact(Timeout = 5000)]
    public void Validate_ValidExpressionWithNestedLet_ShouldPass()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({}, {}),
    AddColumn = Table.AddColumn(Source, ""Value"", 
        each let
            BaseValue = 100,
            Calculated = BaseValue * 2
        in
            Calculated
    )
in
    AddColumn";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions());

        // Assert
        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
    }

    #endregion

    #region Structure Validation

    [Fact(Timeout = 5000)]
    public void Validate_MissingLet_ShouldFail()
    {
        // Arrange
        var expression = @"Source = Table.FromRows({}, {})
in
    Source";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions());

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "structure_error" && e.Message.Contains("let...in"));
    }

    [Fact(Timeout = 5000)]
    public void Validate_MissingIn_ShouldFail()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({}, {})";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions());

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "structure_error" && e.Message.Contains("let...in"));
    }

    [Fact(Timeout = 5000)]
    public void Validate_EmptyAfterIn_ShouldFail()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({}, {})
in";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions());

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "structure_error" && e.Message.Contains("final step"));
    }

    #endregion

    #region Field Self-Reference Validation

    [Fact(Timeout = 5000)]
    public void Validate_FieldSelfReferenceInRecord_ShouldFail()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({}, {}),
    AddColumn = Table.AddColumn(Source, ""Test"", 
        each [
            BaseValue = 100,
            Calculated = [BaseValue] * 2
        ]
    )
in
    AddColumn";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckFieldReferences = true });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "field_self_reference");
        Assert.NotNull(result.SafetyChecks);
        Assert.False(result.SafetyChecks.NoFieldSelfReferences);
    }

    [Fact(Timeout = 5000)]
    public void Validate_FieldSelfReferenceInListGenerate_ShouldFail()
    {
        // Arrange
        var expression = @"let
    Source = List.Generate(
        () => [i = 0],
        each [i] < 10,
        each [i = [i] + 1],
        each [
            Value1 = 100,
            Value2 = [Value1] * 2
        ]
    )
in
    Source";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckFieldReferences = true });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "field_self_reference");
        // Check that the error mentions List.Generate in either message or pattern
        Assert.Contains(result.Errors, e => e.Type == "field_self_reference" && 
            (e.Message.Contains("List.Generate") || e.Pattern?.Contains("List.Generate") == true));
    }

    [Fact(Timeout = 5000)]
    public void Validate_NestedLetAvoidsSelfReference_ShouldPass()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({}, {}),
    AddColumn = Table.AddColumn(Source, ""Test"", 
        each let
            BaseValue = 100,
            Calculated = BaseValue * 2
        in
            [BaseValue = BaseValue, Calculated = Calculated]
    )
in
    AddColumn";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckFieldReferences = true });

        // Assert
        Assert.True(result.IsValid);
        Assert.NotNull(result.SafetyChecks);
        Assert.True(result.SafetyChecks.NoFieldSelfReferences);
    }

    #endregion

    #region Syntax Validation

    [Fact(Timeout = 5000)]
    public void Validate_UnbalancedBrackets_ShouldFail()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({
        {""A"", 100}
    }, type table [ID = text, Value = Int64.Type)
in
    Source";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckSyntax = true });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "syntax_error" && e.Message.Contains("brackets"));
    }

    [Fact(Timeout = 5000)]
    public void Validate_UnbalancedParentheses_ShouldFail()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({
        {""A"", 100}
    }, type table [ID = text, Value = Int64.Type]
in
    Source";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckSyntax = true });

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "syntax_error" && e.Message.Contains("parentheses"));
    }

    [Fact(Timeout = 5000)]
    public void Validate_BalancedBracketsAndParentheses_ShouldPass()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({
        {""A"", 100},
        {""B"", 200}
    }, type table [ID = text, Value = Int64.Type])
in
    Source";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckSyntax = true });

        // Assert
        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Errors, e => e.Type == "syntax_error");
    }

    #endregion

    #region Type Safety Validation

    [Fact(Timeout = 5000)]
    public void Validate_MissingTypeConversion_ShouldWarn()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({
        {""A"", 100}
    }, {""ID"", ""Value""})
in
    Source";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckTypes = true });

        // Assert
        Assert.True(result.IsValid); // Still valid, but has warning
        Assert.Contains(result.Warnings, w => w.Type == "missing_type_conversion");
        Assert.NotNull(result.SafetyChecks);
        Assert.False(result.SafetyChecks.HasTypeConversions);
    }

    [Fact(Timeout = 5000)]
    public void Validate_HasTypeConversion_ShouldPass()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({
        {""A"", 100}
    }, {""ID"", ""Value""}),
    ChangedType = Table.TransformColumnTypes(Source, {
        {""ID"", type text},
        {""Value"", Int64.Type}
    })
in
    ChangedType";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckTypes = true });

        // Assert
        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Warnings, w => w.Type == "missing_type_conversion");
        Assert.NotNull(result.SafetyChecks);
        Assert.True(result.SafetyChecks.HasTypeConversions);
    }

    #endregion

    #region Warnings

    [Fact(Timeout = 5000)]
    public void Validate_RandomValues_ShouldWarn()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({}, {}),
    AddColumn = Table.AddColumn(Source, ""Value"", each Number.Round(1000 + Number.Random() * 5000))
in
    AddColumn";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions());

        // Assert
        Assert.True(result.IsValid);
        Assert.Contains(result.Warnings, w => w.Type == "random_values");
    }

    [Fact(Timeout = 5000)]
    public void Validate_EmptyExpression_ShouldFail()
    {
        // Arrange
        var expression = "";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions());

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "empty_expression");
    }

    [Fact(Timeout = 5000)]
    public void Validate_NullExpression_ShouldFail()
    {
        // Arrange
        string? expression = null;

        // Act
        var result = _validator.Validate(expression!, new ValidationOptions());

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Type == "empty_expression");
    }

    #endregion

    #region Validation Options

    [Fact(Timeout = 5000)]
    public void Validate_WithSyntaxCheckDisabled_ShouldSkipSyntaxValidation()
    {
        // Arrange - Expression with unbalanced brackets but valid structure
        var expression = @"let
    Source = Table.FromRows({
        {""A"", 100}
    }, type table [ID = text, Value = Int64.Type  // Missing closing bracket
in
    Source";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckSyntax = false });

        // Assert
        // Should not have syntax errors when CheckSyntax is false
        Assert.DoesNotContain(result.Errors, e => e.Type == "syntax_error");
        // May still have other errors (structure might fail due to syntax issues)
    }

    [Fact(Timeout = 5000)]
    public void Validate_WithFieldReferenceCheckDisabled_ShouldSkipFieldValidation()
    {
        // Arrange
        var expression = @"let
    Source = Table.FromRows({}, {}),
    AddColumn = Table.AddColumn(Source, ""Test"", 
        each [
            BaseValue = 100,
            Calculated = [BaseValue] * 2  // Self-reference
        ]
    )
in
    AddColumn";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions { CheckFieldReferences = false });

        // Assert
        // Should pass if field reference check is disabled
        Assert.True(result.IsValid);
        Assert.DoesNotContain(result.Errors, e => e.Type == "field_self_reference");
    }

    #endregion

    #region Real-World Examples

    [Fact(Timeout = 5000)]
    public void Validate_RealWorldFactTableExpression_ShouldPass()
    {
        // Arrange - A realistic fact table expression
        var expression = @"let
    Dates = List.Dates(#date(2024,1,1), 365, #duration(1,0,0,0)),
    DateTable = Table.FromList(Dates, Splitter.SplitByNothing(), {""Date""}),
    Campaigns = Table.FromRows({
        {""FB_001"", 5000, 0.02},
        {""GG_001"", 3000, 0.04}
    }, type table [CampaignID = text, BaseImpressions = number, CTR = number]),
    Step1 = Table.AddColumn(DateTable, ""Campaign"", each Campaigns),
    Step2 = Table.ExpandTableColumn(Step1, ""Campaign"", {""CampaignID"", ""BaseImpressions"", ""CTR""}),
    AddImpressions = Table.AddColumn(Step2, ""Impressions"", 
        each Number.Round([BaseImpressions] * (0.8 + Number.Random() * 0.4)), 
        Int64.Type
    ),
    AddClicks = Table.AddColumn(AddImpressions, ""Clicks"",
        each Number.Round([Impressions] * [CTR] * (0.9 + Number.Random() * 0.2)),
        Int64.Type
    ),
    RemoveHelpers = Table.RemoveColumns(AddClicks, {""BaseImpressions"", ""CTR""}),
    FinalTable = Table.TransformColumnTypes(RemoveHelpers, {
        {""Date"", type date},
        {""CampaignID"", type text},
        {""Impressions"", Int64.Type},
        {""Clicks"", Int64.Type}
    })
in
    FinalTable";

        // Act
        var result = _validator.Validate(expression, new ValidationOptions());

        // Assert
        Assert.True(result.IsValid);
        Assert.Empty(result.Errors);
        Assert.NotNull(result.Structure);
        Assert.True(result.Structure.HasLetIn);
        Assert.True(result.Structure.UsesTableFunctions);
        // Should warn about random values
        Assert.Contains(result.Warnings, w => w.Type == "random_values");
    }

    #endregion
}

