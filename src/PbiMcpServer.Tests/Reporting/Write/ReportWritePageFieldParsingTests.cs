using System.Text.Json;
using PbiMcpServer.Capabilities.Reporting.Write;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

/// <summary>
/// Tests for report_write_page field parsing.
///
/// Background: passing fields as "Table.Column" strings crashed with the System.Text.Json internal
/// "The requested operation requires an element of type 'Object', but the target element has type
/// 'String'" - JsonElement.TryGetProperty throws on a non-object element rather than returning false,
/// so the tool's own validation errors never got a chance to fire.
/// </summary>
public class ReportWritePageFieldParsingTests
{
    private static JsonElement Root(string json) => JsonDocument.Parse(json).RootElement;

    [Fact]
    public void ParseVisuals_AcceptsQualifiedStringFields()
    {
        var root = Root(
            """
            { "visuals": [ { "type": "card", "x": 16, "y": 8, "width": 620, "height": 70,
              "fields": ["DimMatch.Scoreline"] } ] }
            """);

        var visuals = ParseVisuals(root, out var error);

        Assert.Null(error);
        var field = Assert.Single(Assert.Single(visuals).Fields);
        Assert.Equal("DimMatch", field.Table);
        Assert.Equal("Scoreline", field.Name);
    }

    [Fact]
    public void ParseVisuals_SplitsOnTheFirstDotSoColumnNamesMayContainDots()
    {
        var root = Root(
            """
            { "visuals": [ { "type": "card", "x": 0, "y": 0, "width": 10, "height": 10,
              "fields": ["FactTeamMatchStats.Pass Accuracy %", "FactStats.My.Measure"] } ] }
            """);

        var visuals = ParseVisuals(root, out var error);

        Assert.Null(error);
        var fields = Assert.Single(visuals).Fields;
        Assert.Equal("FactTeamMatchStats", fields[0].Table);
        Assert.Equal("Pass Accuracy %", fields[0].Name);
        Assert.Equal("FactStats", fields[1].Table);
        Assert.Equal("My.Measure", fields[1].Name);
    }

    [Fact]
    public void ParseVisuals_StillAcceptsTheObjectForm()
    {
        var root = Root(
            """
            { "visuals": [ { "type": "card", "x": 0, "y": 0, "width": 10, "height": 10,
              "fields": [{ "table": "DimMatch", "name": "Scoreline", "kind": "measure" }] } ] }
            """);

        var visuals = ParseVisuals(root, out var error);

        Assert.Null(error);
        var field = Assert.Single(Assert.Single(visuals).Fields);
        Assert.Equal("DimMatch", field.Table);
        Assert.Equal("Scoreline", field.Name);
        Assert.Equal("measure", field.Kind);
    }

    [Fact]
    public void ParseVisuals_AcceptsBothFormsInOneVisual()
    {
        var root = Root(
            """
            { "visuals": [ { "type": "card", "x": 0, "y": 0, "width": 10, "height": 10,
              "fields": ["DimMatch.Scoreline", { "table": "FactStats", "name": "Goals" }] } ] }
            """);

        var visuals = ParseVisuals(root, out var error);

        Assert.Null(error);
        Assert.Equal(2, Assert.Single(visuals).Fields.Count);
    }

    [Fact]
    public void ParseVisuals_ReportsAnUnqualifiedStringFieldInsteadOfCrashing()
    {
        var root = Root(
            """
            { "visuals": [ { "type": "card", "x": 0, "y": 0, "width": 10, "height": 10,
              "fields": ["Scoreline"] } ] }
            """);

        var visuals = ParseVisuals(root, out var error);

        Assert.Empty(visuals);
        Assert.NotNull(error);
        Assert.Contains("Table.Column", error);
        // The System.Text.Json internal must never reach the caller again.
        Assert.DoesNotContain("requires an element of type", error);
    }

    [Theory]
    [InlineData(".Scoreline")]  // no table
    [InlineData("DimMatch.")]   // no column
    public void ParseVisuals_RejectsMalformedQualifiedNames(string field)
    {
        var root = Root(
            $$"""
            { "visuals": [ { "type": "card", "x": 0, "y": 0, "width": 10, "height": 10,
              "fields": ["{{field}}"] } ] }
            """);

        ParseVisuals(root, out var error);

        Assert.NotNull(error);
        Assert.Contains("Table.Column", error);
    }

    [Fact]
    public void ParseVisuals_ReportsANumericFieldEntryClearly()
    {
        var root = Root(
            """
            { "visuals": [ { "type": "card", "x": 0, "y": 0, "width": 10, "height": 10,
              "fields": [42] } ] }
            """);

        ParseVisuals(root, out var error);

        Assert.NotNull(error);
        Assert.Contains("Number", error);
    }

    [Fact]
    public void ParseVisuals_ReportsAScalarVisualInsteadOfCrashing()
    {
        // A scalar where a visual object belongs used to throw inside ReadString's TryGetProperty.
        var root = Root("""{ "visuals": ["not-a-visual"] }""");

        ParseVisuals(root, out var error);

        Assert.NotNull(error);
        Assert.DoesNotContain("requires an element of type", error);
    }

    private static IReadOnlyList<ReportWritePage.VisualInput> ParseVisuals(JsonElement root, out string? error)
        => ReportWritePage.ParseVisuals(root, out error);
}
