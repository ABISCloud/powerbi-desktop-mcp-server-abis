using PbiMcpServer.Infrastructure.Validation;
using Xunit;

namespace PbiMcpServer.Tests.Infrastructure.Validation;

public class DaxExpressionValidatorReferenceTests
{
    private readonly DaxExpressionValidator _validator = new();

    [Fact]
    public void ValidateReferences_RejectsUnknownTableReference()
    {
        var result = _validator.ValidateReferences(
            "SUM('Unknown'[Amount])",
            new HashSet<string>(new[] { "Sales" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Unknown", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateReferences_RejectsUnknownMeasureReference()
    {
        var result = _validator.ValidateReferences(
            "DIVIDE([Total Sales], [Unknown Measure])",
            new HashSet<string>(new[] { "Sales" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(new[] { "Total Sales" }, StringComparer.OrdinalIgnoreCase));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("Unknown Measure", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateReferences_AcceptsKnownReferences()
    {
        var result = _validator.ValidateReferences(
            "DIVIDE([Total Sales], [Total Cost])",
            new HashSet<string>(new[] { "Sales" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(new[] { "Total Sales", "Total Cost" }, StringComparer.OrdinalIgnoreCase));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ValidateReferences_AcceptsUnquotedTableQualifiedColumn()
    {
        // Regression: SUM(FactEvents[minute]) was misclassified as a measure reference
        // and rejected with "Measure reference '[minute]' does not exist".
        var result = _validator.ValidateReferences(
            "SUM(FactEvents[minute])",
            new HashSet<string>(new[] { "FactEvents" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(new[] { "minute" }, StringComparer.OrdinalIgnoreCase));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ValidateReferences_AcceptsQuotedTableQualifiedColumn()
    {
        var result = _validator.ValidateReferences(
            "SUM('Fact Events'[minute])",
            new HashSet<string>(new[] { "Fact Events" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(new[] { "minute" }, StringComparer.OrdinalIgnoreCase));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ValidateReferences_RejectsUnknownUnquotedTable()
    {
        var result = _validator.ValidateReferences(
            "SUM(UnknownTable[minute])",
            new HashSet<string>(new[] { "FactEvents" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(new[] { "minute" }, StringComparer.OrdinalIgnoreCase));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("UnknownTable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateReferences_RejectsUnknownColumnOnKnownTable()
    {
        var result = _validator.ValidateReferences(
            "SUM(FactEvents[minut])",
            new HashSet<string>(new[] { "FactEvents" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(new[] { "minute" }, StringComparer.OrdinalIgnoreCase));

        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Contains("[minut]", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateReferences_SkipsColumnCheckWhenColumnCatalogUnavailable()
    {
        var result = _validator.ValidateReferences(
            "SUM(FactEvents[minute])",
            new HashSet<string>(new[] { "FactEvents" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ValidateReferences_AcceptsVirtualValueColumnFromGenerateSeries()
    {
        // Regression: [Value] produced by GENERATESERIES is not in the model catalog
        // and was rejected as a missing measure.
        var result = _validator.ValidateReferences(
            "MAXX( GENERATESERIES(0, 90, 1), VAR w = [Value] RETURN w )",
            new HashSet<string>(new[] { "FactEvents" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ValidateReferences_TreatsKeywordBeforeBracketAsBareReference()
    {
        // "RETURN [Total Sales]" must not treat RETURN as a table qualifier.
        var result = _validator.ValidateReferences(
            "VAR x = 1 RETURN [Total Sales]",
            new HashSet<string>(new[] { "Sales" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(new[] { "Total Sales" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.True(result.IsValid);
    }

    [Fact]
    public void ValidateReferences_IgnoresBracketsInsideStringLiterals()
    {
        var result = _validator.ValidateReferences(
            "IF(TRUE(), \"see [Not A Ref] here\", \"other\")",
            new HashSet<string>(new[] { "Sales" }, StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            new HashSet<string>(StringComparer.OrdinalIgnoreCase));

        Assert.True(result.IsValid);
    }
}
