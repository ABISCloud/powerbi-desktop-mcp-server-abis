using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Reporting.Write;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Reporting;
using PbiMcpServer.Services.Reporting.Write;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;
using Xunit;
using TabularModel = Microsoft.AnalysisServices.Tabular.Model;

namespace PbiMcpServer.Tests.Reporting.Write;

/// <summary>
/// report_write_page and report_rollback called the way a client calls them, against real folders.
///
/// Both tools copy or replace the whole folder that contains report.json, so the checks that matter
/// are about what they refuse to touch and what they leave behind. Regression: with a path such as
/// Documents\report.json, every write copied all of Documents and a rollback deleted it.
///
/// The tools are switched on by the REPORTING_CRUD_ENABLED environment variable, which is why this
/// class runs in the non-parallel collection and restores the variable afterwards.
/// </summary>
[Collection(ProcessEnvironmentCollection.Name)]
public class ReportWriteToolTests : IDisposable
{
    private const string FeatureFlag = "REPORTING_CRUD_ENABLED";
    private const string EmptyReport = @"{""config"":""{}"",""layoutOptimization"":0,""sections"":[]}";
    private const string OneTextbox =
        @"[{ ""type"": ""textbox"", ""text"": ""Hello"", ""x"": 10, ""y"": 10, ""width"": 300, ""height"": 60 }]";

    private readonly string? _previousFlag;
    private readonly string _root;
    private readonly ReportWritePage _writePage;
    private readonly ReportRollback _rollback;

    public ReportWriteToolTests()
    {
        _previousFlag = Environment.GetEnvironmentVariable(FeatureFlag);
        Environment.SetEnvironmentVariable(FeatureFlag, "true");

        _root = Path.Combine(Path.GetTempPath(), "report_write_tool_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);

        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.GetModel()).Returns(new TabularModel());

        var pathResolver = new ReportPathResolver(workspaceService: null);
        var snapshotService = new ReportSnapshotService();
        var lockDetector = new DesktopReportLockDetector(
            new PortDiscoveryService(logger: null, workspacePathOverride: Path.Combine(_root, "no-desktop-here")));

        _writePage = new ReportWritePage(
            pathResolver,
            new FieldReferenceResolver(new ModelStateCache(modelOps.Object)),
            snapshotService,
            lockDetector,
            new ReportWriteValidator(new ReportJsonAnalyzer()));
        _rollback = new ReportRollback(pathResolver, snapshotService, lockDetector);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable(FeatureFlag, _previousFlag);
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string BackupsRoot => Path.Combine(_root, "_report_write_backups");

    private string CreateFolder(string name, params (string File, string Content)[] files)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        foreach (var (file, content) in files)
            File.WriteAllText(Path.Combine(folder, file), content);
        return folder;
    }

    private static Dictionary<string, string> ReadTree(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f), File.ReadAllText);

    private static string Arguments(string reportJsonPath, string extra = "") =>
        $@"{{ ""reportPath"": {JsonSerializer.Serialize(reportJsonPath)}, ""pageName"": ""Overview"", ""visuals"": {OneTextbox}{extra} }}";

    private async Task<JsonElement> WritePage(string argumentsJson)
    {
        using var arguments = JsonDocument.Parse(argumentsJson);
        return JsonSerializer.SerializeToElement(await _writePage.HandleAsync(arguments.RootElement));
    }

    private async Task<JsonElement> Rollback(string reportJsonPath)
    {
        using var arguments = JsonDocument.Parse($@"{{ ""reportPath"": {JsonSerializer.Serialize(reportJsonPath)} }}");
        return JsonSerializer.SerializeToElement(await _rollback.HandleAsync(arguments.RootElement));
    }

    private static void AssertRefused(JsonElement result, string expectedCode)
    {
        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.Equal(expectedCode, result.GetProperty("error").GetProperty("code").GetString());
    }

    // ── A folder that is not a report folder is never copied or replaced ──────

    [Fact(Timeout = 10000)]
    public async Task WritePage_OutsideAReportFolder_IsRefused_AndCopiesNothing()
    {
        var documents = CreateFolder("Documents", ("report.json", EmptyReport), ("taxes.xlsx", "private"));
        var before = ReadTree(documents);

        var result = await WritePage(Arguments(Path.Combine(documents, "report.json")));

        AssertRefused(result, "NotAReportFolder");
        Assert.Equal(before, ReadTree(documents));
        Assert.False(Directory.Exists(BackupsRoot));
    }

    [Fact(Timeout = 10000)]
    public async Task Rollback_OutsideAReportFolder_IsRefused_AndLeavesTheFolderAlone()
    {
        var documents = CreateFolder("Documents", ("report.json", EmptyReport), ("taxes.xlsx", "private"));
        var before = ReadTree(documents);

        var result = await Rollback(Path.Combine(documents, "report.json"));

        AssertRefused(result, "NotAReportFolder");
        Assert.Equal(before, ReadTree(documents));
    }

    [Theory(Timeout = 10000)]
    [InlineData("theme.json")]              // inside a report folder, but not report.json
    [InlineData("definition/report.json")]  // report.json, but not directly inside the report folder
    public async Task WritePage_OnAnotherFileInsideAReportFolder_IsRefused(string relativePath)
    {
        var report = CreateFolder("Sales.Report", ("report.json", EmptyReport));

        var result = await WritePage(Arguments(Path.Combine(report, relativePath)));

        AssertRefused(result, "NotAReportFolder");
        Assert.False(Directory.Exists(BackupsRoot));
    }

    // ── A rejected call leaves nothing behind ─────────────────────────────────

    [Theory(Timeout = 10000)]
    [InlineData(@", ""pageBackground"": ""#0E1216""")]
    [InlineData(@", ""pageWallpaper"": { ""transparency"": 20 }")]
    public async Task WritePage_WithAnInvalidPageFill_IsRefused_BeforeAnySnapshotIsTaken(string invalidArgument)
    {
        var report = CreateFolder("Sales.Report", ("report.json", EmptyReport));
        var before = ReadTree(report);

        var result = await WritePage(Arguments(Path.Combine(report, "report.json"), invalidArgument));

        AssertRefused(result, "InvalidArgument");
        Assert.Equal(before, ReadTree(report));
        Assert.False(Directory.Exists(BackupsRoot));
    }

    // ── Write, then roll back ─────────────────────────────────────────────────

    [Fact(Timeout = 10000)]
    public async Task WritePage_ThenRollback_PutsTheReportBackExactly()
    {
        var report = CreateFolder("Sales.Report", ("report.json", EmptyReport), ("definition.pbir", "pbir"));
        var reportJson = Path.Combine(report, "report.json");
        var original = ReadTree(report);

        var written = await WritePage(Arguments(reportJson));

        Assert.True(written.GetProperty("success").GetBoolean(), written.GetRawText());
        Assert.NotEqual(EmptyReport, File.ReadAllText(reportJson));
        Assert.Contains("Overview", File.ReadAllText(reportJson));
        var backupPath = written.GetProperty("backupPath").GetString()!;
        Assert.Equal(BackupsRoot, Path.GetDirectoryName(backupPath));

        var rolledBack = await Rollback(reportJson);

        Assert.True(rolledBack.GetProperty("success").GetBoolean(), rolledBack.GetRawText());
        Assert.Equal(backupPath, rolledBack.GetProperty("restoredFrom").GetString());
        Assert.Equal(original, ReadTree(report));
        // Nothing but the report and its backups: no staging or replaced folders left over.
        Assert.Equal(
            new[] { "Sales.Report", "_report_write_backups" },
            Directory.GetDirectories(_root).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact(Timeout = 10000)]
    public async Task Rollback_WithoutAnySnapshot_SaysSo_AndChangesNothing()
    {
        var report = CreateFolder("Sales.Report", ("report.json", EmptyReport));
        var before = ReadTree(report);

        var result = await Rollback(Path.Combine(report, "report.json"));

        AssertRefused(result, "NoSnapshotFound");
        Assert.Equal(before, ReadTree(report));
    }

    // ── Reports that Power BI Desktop saved in the PBIR format ───────────────

    private static void ConvertToPbir(string report)
    {
        File.Delete(Path.Combine(report, "report.json"));
        Directory.CreateDirectory(Path.Combine(report, "definition", "pages"));
        File.WriteAllText(Path.Combine(report, "definition", "pages", "pages.json"), @"{ ""pageOrder"": [] }");
    }

    [Theory(Timeout = 10000)]
    [InlineData(false)]
    [InlineData(true)] // a leftover report.json next to the definition folder
    public async Task WritePage_OnAPbirReport_IsRefused_AndChangesNothing(bool withReportJson)
    {
        var report = CreateFolder("Sales.Report");
        ConvertToPbir(report);
        if (withReportJson) File.WriteAllText(Path.Combine(report, "report.json"), EmptyReport);
        var before = ReadTree(report);

        var result = await WritePage(Arguments(Path.Combine(report, "report.json")));

        AssertRefused(result, "PbirNotSupported");
        Assert.Equal(before, ReadTree(report));
        Assert.False(Directory.Exists(BackupsRoot));
    }

    [Fact(Timeout = 10000)]
    public async Task Rollback_AfterTheReportBecamePbir_IsRefused_UnlessForced()
    {
        var report = CreateFolder("Sales.Report", ("report.json", EmptyReport));
        var reportJson = Path.Combine(report, "report.json");
        Assert.True((await WritePage(Arguments(reportJson))).GetProperty("success").GetBoolean());
        ConvertToPbir(report);
        var before = ReadTree(report);

        AssertRefused(await Rollback(reportJson), "ReportFormatChanged");
        Assert.Equal(before, ReadTree(report));

        using var forced = JsonDocument.Parse($@"{{ ""reportPath"": {JsonSerializer.Serialize(reportJson)}, ""force"": true }}");
        var result = JsonSerializer.SerializeToElement(await _rollback.HandleAsync(forced.RootElement));
        Assert.True(result.GetProperty("success").GetBoolean(), result.GetRawText());
        Assert.Equal(EmptyReport, File.ReadAllText(reportJson));
    }

    // ── Feature flag ──────────────────────────────────────────────────────────

    [Theory(Timeout = 10000)]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("1")]
    public async Task BothTools_AreOff_UnlessTheFlagIsExactlyTrue(string? flagValue)
    {
        var report = CreateFolder("Sales.Report", ("report.json", EmptyReport));
        var reportJson = Path.Combine(report, "report.json");
        Environment.SetEnvironmentVariable(FeatureFlag, flagValue);

        AssertRefused(await WritePage(Arguments(reportJson)), "FeatureDisabled");
        AssertRefused(await Rollback(reportJson), "FeatureDisabled");
        Assert.Equal(EmptyReport, File.ReadAllText(reportJson));
        Assert.False(Directory.Exists(BackupsRoot));
    }
}
