using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using PbiMcpServer.Services.Reporting.Pbir;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Pbir;

/// <summary>Finding a report, telling its format, and converting PBIR to the report.json layout.</summary>
public sealed class PbirReportTests : IDisposable
{
    private const string OnePage = """{ "config": "{}", "sections": [{ "name": "s1", "displayName": "S1", "visualContainers": [] }] }""";
    private readonly PbirProject _project = new();

    public void Dispose() => _project.Dispose();

    // ── Locating ─────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("")]
    [InlineData("Sample.pbip")]
    [InlineData("Sample.Report")]
    [InlineData("Sample.Report/")]
    [InlineData("Sample.Report/definition.pbir")]
    [InlineData("Sample.Report/definition")]
    [InlineData("Sample.Report/definition/report.json")]
    [InlineData("Sample.Report/definition/pages")]
    [InlineData("Sample.Report/definition/pages/p1")]
    [InlineData("Sample.Report/definition/pages/p1/visuals/v_table")]
    [InlineData("Sample.Report/report.json")] // the path from before Desktop converted the report
    public void EveryPathIntoAPbirProject_FindsTheReport(string input)
    {
        var location = PbirReportLocator.Locate(Path.Combine(_project.Folder, input));

        Assert.Equal(_project.Report, location.Root);
        Assert.Equal(ReportFormat.Pbir, location.Format);
    }

    [Fact]
    public void DefinitionPbir_DoesNotMakeALegacyReportPbir()
    {
        _project.Write("Old.Report/definition.pbir", """{ "version": "4.0" }""");
        var file = _project.Write("Old.Report/report.json", OnePage);

        var location = PbirReportLocator.Locate(file);

        Assert.Equal(ReportFormat.Legacy, location.Format);
        Assert.Equal(file, location.LegacyReportPath);
    }

    [Fact]
    public async Task BothLayouts_AreAmbiguous_AndAreNotRead()
    {
        _project.Write("Sample.Report/report.json", OnePage);

        Assert.Equal(ReportFormat.Ambiguous, PbirReportLocator.Locate(_project.Report).Format);
        await AssertFails(ReportSourceException.FormatAmbiguous, _project.Report);
    }

    [Fact]
    public async Task MissingPagesFile_IsNamed()
    {
        File.Delete(_project.PathOf("Sample.Report", "definition", "pages", "pages.json"));

        var error = await AssertFails(ReportSourceException.PbirIncomplete, _project.Report);

        Assert.Contains("pages.json", error.Message);
    }

    [Fact]
    public async Task CopyNextToThePbip_IsNotReadInsteadOfTheReport()
    {
        var copy = _project.Write("report.json", OnePage);

        var source = await ReportSourceReader.ReadAsync(copy);

        Assert.Equal(_project.Report, source.Path);
        Assert.Contains(source.Warnings, warning => warning.Contains(copy));
    }

    [Theory]
    [InlineData("C:\\does-not-exist\\Sales.Report\\report.json")]
    [InlineData("bad\0path")]
    public async Task NoReportAtThePath_IsReported(string path) => await AssertFails(ReportSourceException.FormatUnknown, path);

    // ── Converting ───────────────────────────────────────────────────────────

    /// <summary>The expected files come from the converter in ABIS Desktop. See Fixtures/README.md.</summary>
    [Fact]
    public void Conversion_GivesTheSameResultAsAbisDesktop()
    {
        var expected = JsonNode.Parse(File.ReadAllText(Path.Combine(PbirProject.FixtureFolder, "expected.legacy.json")));

        var result = PbirToLegacyConverter.Convert(_project.Report);

        Assert.Equal(Normalize(expected)!.ToJsonString(), Normalize(result.Report)!.ToJsonString());
        Assert.Equal(
            (3, 5, 1, 3, 4),
            (result.Stats.Pages, result.Stats.Visuals, result.Stats.Groups, result.Stats.VisualsWithQuery, result.Stats.DistinctFieldRefs));
        Assert.Contains("p3", Assert.Single(result.Warnings));
    }

    [Fact]
    public void Fingerprint_IsTheSameAsInAbisDesktop_AndChangesWithTheReport()
    {
        var expected = File.ReadAllText(Path.Combine(PbirProject.FixtureFolder, "expected.fingerprint.txt")).Trim();
        Assert.Equal(expected, PbirFingerprint.Compute(Path.Combine(PbirProject.FixtureFolder, "Sample.Report")));

        _project.Write("Sample.Report/definition/pages/p3/page.json", """{ "name": "p3", "displayName": "Renamed" }""");
        Assert.NotEqual(expected, PbirFingerprint.Compute(_project.Report));
    }

    [Fact]
    public async Task BrokenVisualFile_StopsTheConversion_AndIsNamed()
    {
        _project.Write("Sample.Report/definition/pages/p1/visuals/v_table/visual.json", "{ nope");

        var error = await AssertFails(ReportSourceException.PbirInvalidJson, _project.Report);

        Assert.Contains(Path.Combine("v_table", "visual.json"), error.Message);
    }

    [Fact]
    public void HiddenVisual_StaysMarkedAsHidden()
    {
        _project.Write(
            "Sample.Report/definition/pages/p3/visuals/v_card/visual.json",
            """{ "name": "v_card", "position": { "x": 1, "y": 2, "width": 3, "height": 4 }, "visual": { "visualType": "card" }, "isHidden": true }""");

        var report = Normalize(PbirToLegacyConverter.Convert(_project.Report).Report)!;

        var visual = report["sections"]![2]!["visualContainers"]![0]!["config"]!["singleVisual"]!;
        Assert.Equal("hidden", (string?)visual["display"]!["mode"]);
    }

    [Fact]
    public void PartsThatAreLeftOut_AreReported()
    {
        _project.Write("Sample.Report/definition/bookmarks/b1.bookmark.json", "{}");
        _project.Write("Sample.Report/definition/reportExtensions.json", "{}");

        var warnings = PbirToLegacyConverter.Convert(_project.Report).Warnings;

        Assert.Contains(warnings, warning => warning.StartsWith("1 bookmark(s)", StringComparison.Ordinal));
        Assert.Contains(warnings, warning => warning.Contains("reportExtensions.json"));
    }

    private static async Task<ReportSourceException> AssertFails(string code, string path)
    {
        var error = await Assert.ThrowsAsync<ReportSourceException>(() => ReportSourceReader.ReadAsync(path));
        Assert.Equal(code, error.Code);
        return error;
    }

    /// <summary>
    /// report.json stores config and filters as text. This parses them, sorts the keys and writes numbers one
    /// way, so that only real differences count.
    /// </summary>
    private static JsonNode? Normalize(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                return new JsonObject(obj
                    .OrderBy(item => item.Key, StringComparer.Ordinal)
                    .Select(item => KeyValuePair.Create(item.Key, Normalize(item.Value))));
            case JsonArray array:
                return new JsonArray(array.Select(Normalize).ToArray());
            case JsonValue when node.GetValueKind() == JsonValueKind.Number:
                return double.Parse(node.ToJsonString(), CultureInfo.InvariantCulture);
            case JsonValue when node.GetValueKind() == JsonValueKind.String && (string?)node is { Length: > 0 } text && text[0] is '{' or '[':
                return Normalize(JsonNode.Parse(text));
            default:
                return node?.DeepClone();
        }
    }
}
