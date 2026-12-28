using System.Text.Json;
using PbiMcpServer.Capabilities;
using PbiMcpServer.Capabilities.Reporting;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Reporting;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Pbir;

/// <summary>The report tools on a PBIR report, called the way a client calls them.</summary>
public sealed class PbirReportToolTests : IDisposable
{
    private static readonly ReportPathResolver Resolver = new(workspaceService: null);
    private readonly PbirProject _project = new();

    public void Dispose() => _project.Dispose();

    private static async Task<JsonElement> Call(IMcpCapability tool, object input)
        => JsonSerializer.SerializeToElement(await tool.HandleAsync(JsonSerializer.SerializeToElement(input)));

    private static Task<JsonElement> Convert(object input) => Call(new ReportPbirToLegacyCapability(Resolver), input);

    [Fact]
    public async Task ReportDecode_ListsThePages()
    {
        var result = await Call(new ReportDecodeCapability(Resolver), new { reportPath = _project.PathOf("Sample.pbip") });

        Assert.Equal("pbir", result.GetProperty("sourceFormat").GetString());
        Assert.Equal(
            new[] { ("Overview", 4), ("Trend", 1), ("Extra", 0) },
            result.GetProperty("pages").EnumerateArray().Select(page => (page.GetProperty("pageName").GetString()!, page.GetProperty("visualCount").GetInt32())));
    }

    [Fact]
    public async Task ReportJson_ReturnsTheReportJsonLayout()
    {
        var result = await Call(new ReportJsonCapability(Resolver), new { reportPath = _project.Report });

        Assert.Equal("pbir", result.GetProperty("sourceFormat").GetString());
        Assert.Equal(3, result.GetProperty("report").GetProperty("sections").GetArrayLength());
    }

    [Fact]
    public async Task AnalyzeReportPages_FindsTheFieldsInUse()
    {
        var result = await Call(new ModelAnalyzeReport(Resolver, new ReportJsonAnalyzer()), new { reportPath = _project.Report });

        Assert.Equal(3, result.GetProperty("pageCount").GetInt32());
        var fields = result.GetProperty("entityUsage").EnumerateArray().Select(entry => entry.GetProperty("Entity").GetString()).ToList();
        Assert.Contains("Sales.Total", fields);
        Assert.Contains("Sum(Sales.Amount)", fields);
    }

    [Fact]
    public async Task ReadTools_StillReadAReportJson()
    {
        var file = _project.Write("Old.Report/report.json", """{ "sections": [{ "name": "s1", "displayName": "Old page", "visualContainers": [] }] }""");

        var result = await Call(new ReportDecodeCapability(Resolver), new { reportPath = file });

        Assert.Equal("legacy", result.GetProperty("sourceFormat").GetString());
        Assert.Equal(file, result.GetProperty("reportPath").GetString());
        Assert.Equal(1, result.GetProperty("pageCount").GetInt32());
    }

    [Fact]
    public async Task Convert_WritesOneFile_AndLeavesTheProjectAlone()
    {
        var before = _project.Snapshot();
        var output = _project.PathOf("converted", "report.json");

        var result = await Convert(new { reportPath = _project.Report, outputPath = output });

        Assert.True(result.GetProperty("success").GetBoolean(), result.ToString());
        Assert.Equal(5, result.GetProperty("stats").GetProperty("visuals").GetInt32());
        Assert.Equal(new[] { output }, Directory.GetFiles(Path.GetDirectoryName(output)!));
        Assert.Equal(before, _project.Snapshot());

        // The result is itself a report the tools can read, and a second run may replace it.
        Assert.Equal(3, (await Call(new ReportDecodeCapability(Resolver), new { reportPath = output })).GetProperty("pageCount").GetInt32());
        Assert.True((await Convert(new { reportPath = _project.Report, outputPath = output })).GetProperty("success").GetBoolean());
    }

    [Theory]
    [InlineData("Sample.Report/report.json", "OUTPUT_INSIDE_PROJECT_FOLDER")]
    [InlineData("Sample.Report/deeper/out.json", "OUTPUT_INSIDE_PROJECT_FOLDER")]
    [InlineData("other/../Sample.Report/out.json", "OUTPUT_INSIDE_PROJECT_FOLDER")]
    [InlineData("Other.Report/report.json", "OUTPUT_INSIDE_PROJECT_FOLDER")]
    [InlineData("Sample.SemanticModel/report.json", "OUTPUT_INSIDE_PROJECT_FOLDER")]
    [InlineData("settings.json", "OUTPUT_FILE_EXISTS")]
    [InlineData("out.txt", "OUTPUT_PATH_INVALID")]
    public async Task Convert_RefusesPathsItMustNotWriteTo(string relativePath, string code)
    {
        var settings = _project.Write("settings.json", """{ "keep": "me" }""");
        var before = _project.Snapshot();

        var result = await Convert(new { reportPath = _project.Report, outputPath = Path.Combine(_project.Folder, relativePath) });

        Assert.Equal(code, result.GetProperty("errorCode").GetString());
        Assert.Equal(before, _project.Snapshot());
        Assert.Contains("keep", File.ReadAllText(settings));
    }

    [Fact]
    public async Task Convert_RefusesARelativeOutputPath()
        => Assert.Equal("OUTPUT_PATH_INVALID", (await Convert(new { reportPath = _project.Report, outputPath = "report.json" })).GetProperty("errorCode").GetString());

    [Fact]
    public async Task Convert_DryRun_WritesNothing()
    {
        var output = _project.PathOf("converted", "report.json");

        var result = await Convert(new { reportPath = _project.Report, outputPath = output, dryRun = true });

        Assert.Equal(3, result.GetProperty("stats").GetProperty("pages").GetInt32());
        Assert.False(Directory.Exists(Path.GetDirectoryName(output)));
    }

    [Fact]
    public async Task Convert_ReturnsTheContent_WhenAsked_AndRefusesWhenItIsTooLarge()
    {
        var result = await Convert(new { reportPath = _project.Report, returnContent = true });
        Assert.Equal(3, result.GetProperty("content").GetProperty("sections").GetArrayLength());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("outputPath").ValueKind);

        var text = new string('x', ReportPbirToLegacyCapability.MaxInlineBytes);
        _project.Write("Sample.Report/definition/pages/p3/page.json", $$"""{ "name": "p3", "displayName": "{{text}}" }""");
        var tooLarge = await Convert(new { reportPath = _project.Report, returnContent = true });
        Assert.Equal("CONTENT_TOO_LARGE", tooLarge.GetProperty("errorCode").GetString());
    }

    [Fact]
    public async Task Convert_OnAReportJson_SaysThereIsNothingToDo()
    {
        var file = _project.Write("Old.Report/report.json", """{ "sections": [] }""");

        var result = await Convert(new { reportPath = file });

        Assert.Equal("NOT_PBIR", result.GetProperty("errorCode").GetString());
        Assert.Equal(file, result.GetProperty("reportPath").GetString());
    }
}
