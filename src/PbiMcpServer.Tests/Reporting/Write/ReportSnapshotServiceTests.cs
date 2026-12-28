using System.Text.Json;
using PbiMcpServer.Services.Reporting.Write;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

/// <summary>
/// The snapshot service copies a whole folder and, on restore, replaces one.
/// Regression: it used to act on whatever folder contained the given report.json path — with
/// C:\Users\x\Documents\report.json it copied all of Documents, and rollback deleted Documents
/// recursively before copying the snapshot back.
/// </summary>
public class ReportSnapshotServiceTests : IDisposable
{
    private readonly string _root;
    private readonly ReportSnapshotService _service = new();

    public ReportSnapshotServiceTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "report_snapshot_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private string CreateFolder(string name, params (string RelativePath, string Content)[] files)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        foreach (var (relativePath, content) in files)
        {
            var path = Path.Combine(folder, relativePath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        return folder;
    }

    private string CreateReportFolder(string name = "Sales.Report") => CreateFolder(
        name,
        ("report.json", @"{""version"":1}"),
        ("definition.pbir", "pbir"),
        (Path.Combine("StaticResources", "theme.json"), "theme"));

    private static Dictionary<string, string> ReadTree(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f), File.ReadAllText);

    private string BackupsRoot => Path.Combine(_root, "_report_write_backups");

    // ── Which folders are accepted ────────────────────────────────────────────

    [Theory]
    [InlineData("Sales.Report", "report.json", true)]
    [InlineData("sales.report", "REPORT.JSON", true)]
    [InlineData("Documents", "report.json", false)]
    [InlineData("Sales.Report", "theme.json", false)]
    [InlineData("Sales.Report", "definition/report.json", false)]
    [InlineData(".Report", "report.json", false)]
    [InlineData("Sales.Report.bak", "report.json", false)]
    [InlineData("Sales.SemanticModel", "report.json", false)]
    public void TryGetReportFolder_AcceptsOnlyReportJsonDirectlyInsideAReportFolder(string folder, string file, bool expected)
    {
        var path = Path.Combine(_root, folder, file);

        var accepted = ReportSnapshotService.TryGetReportFolder(path, out var reportFolder);

        Assert.Equal(expected, accepted);
        Assert.Equal(expected ? Path.Combine(_root, folder) : string.Empty, reportFolder);
    }

    [Fact]
    public void TryGetReportFolder_ResolvesRelativeSegmentsBeforeChecking()
    {
        // "Sales.Report/../Documents/report.json" really points into Documents.
        var path = Path.Combine(_root, "Sales.Report", "..", "Documents", "report.json");

        Assert.False(ReportSnapshotService.TryGetReportFolder(path, out _));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void TryGetReportFolder_RefusesEmptyPath(string? path)
    {
        Assert.False(ReportSnapshotService.TryGetReportFolder(path, out _));
    }

    // ── A folder that is not a report folder is never copied or replaced ──────

    [Fact]
    public void CreateSnapshot_RefusesFolderThatIsNotAReportFolder()
    {
        var documents = CreateFolder("Documents", ("report.json", "{}"), ("taxes.xlsx", "private"));

        Assert.Throws<InvalidOperationException>(() => _service.CreateSnapshot(documents));

        Assert.False(Directory.Exists(BackupsRoot));
    }

    [Fact]
    public void Restore_RefusesFolderThatIsNotAReportFolder_AndLeavesItUntouched()
    {
        var report = CreateReportFolder();
        var snapshot = _service.CreateSnapshot(report);
        var documents = CreateFolder("Documents", ("report.json", "{}"), ("taxes.xlsx", "private"));
        var before = ReadTree(documents);

        Assert.Throws<InvalidOperationException>(() => _service.Restore(snapshot, documents));

        Assert.Equal(before, ReadTree(documents));
    }

    [Fact]
    public void ListSnapshots_ForFolderThatIsNotAReportFolder_IsEmpty()
    {
        var documents = CreateFolder("Documents", ("report.json", "{}"));

        Assert.Empty(_service.ListSnapshots(documents));
    }

    // ── Snapshot and restore ──────────────────────────────────────────────────

    [Fact]
    public void Restore_BringsBackTheSnapshotExactly_AndLeavesNoTemporaryFolders()
    {
        var report = CreateReportFolder();
        var original = ReadTree(report);
        var snapshot = _service.CreateSnapshot(report);

        File.WriteAllText(Path.Combine(report, "report.json"), @"{""version"":2}");
        File.Delete(Path.Combine(report, "StaticResources", "theme.json"));
        File.WriteAllText(Path.Combine(report, "added-after-snapshot.json"), "new");

        _service.Restore(snapshot, report);

        Assert.Equal(original, ReadTree(report));
        Assert.Equal(
            new[] { "Sales.Report", "_report_write_backups" },
            Directory.GetDirectories(_root).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void Restore_WhenTheSnapshotCannotBeRead_LeavesTheReportFolderAsItWas()
    {
        var report = CreateReportFolder();
        var snapshot = _service.CreateSnapshot(report);
        File.WriteAllText(Path.Combine(report, "report.json"), @"{""version"":2}");
        var beforeRestore = ReadTree(report);

        // Hold one snapshot file exclusively so copying it out fails part-way through the restore.
        using (new FileStream(Path.Combine(snapshot, "StaticResources", "theme.json"),
                   FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.ThrowsAny<Exception>(() => _service.Restore(snapshot, report));
        }

        Assert.Equal(beforeRestore, ReadTree(report));
        Assert.Equal(
            new[] { "Sales.Report", "_report_write_backups" },
            Directory.GetDirectories(_root).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));
    }

    [Fact]
    public void Restore_RefusesAFolderThatIsNotASnapshotOfThatReport()
    {
        var report = CreateReportFolder();
        _service.CreateSnapshot(report);
        var impostor = CreateFolder("NotASnapshot",
            ("report.json", "evil"),
            ("_snapshot_manifest.json", JsonSerializer.Serialize(new SnapshotInfo
            {
                BackupPath = Path.Combine(_root, "NotASnapshot"),
                OriginalPath = report,
                CreatedAtUtc = DateTime.UtcNow
            })));
        var before = ReadTree(report);

        Assert.Throws<InvalidOperationException>(() => _service.Restore(impostor, report));

        Assert.Equal(before, ReadTree(report));
    }

    [Fact]
    public void ListSnapshots_ReportsWhereTheSnapshotIs_NotWhatItsManifestClaims()
    {
        var report = CreateReportFolder();
        var snapshot = _service.CreateSnapshot(report);
        File.WriteAllText(Path.Combine(snapshot, "_snapshot_manifest.json"), JsonSerializer.Serialize(new SnapshotInfo
        {
            BackupPath = Path.Combine(_root, "SomewhereElse"),
            OriginalPath = report,
            CreatedAtUtc = DateTime.UtcNow
        }));

        var listed = Assert.Single(_service.ListSnapshots(report));

        Assert.Equal(snapshot, listed.BackupPath);
    }

    [Fact]
    public void ListSnapshots_IgnoresSnapshotsOfOtherReports()
    {
        var sales = CreateReportFolder("Sales.Report");
        var salesCopy = CreateReportFolder("Sales.Report.Copy.Report");
        var salesSnapshot = _service.CreateSnapshot(sales);
        _service.CreateSnapshot(salesCopy);

        var listed = Assert.Single(_service.ListSnapshots(sales));

        Assert.Equal(salesSnapshot, listed.BackupPath);
    }

    [Fact]
    public void Restore_WhenTheReportFolderIsGone_BringsItBack()
    {
        var report = CreateReportFolder();
        var original = ReadTree(report);
        var snapshot = _service.CreateSnapshot(report);
        Directory.Delete(report, recursive: true);

        _service.Restore(snapshot, report);

        Assert.Equal(original, ReadTree(report));
    }

    [Fact]
    public void CreateSnapshot_SeveralTimesInARow_KeepsEverySnapshotApart()
    {
        // Snapshot folders are named by millisecond. Regression: two snapshots within the same
        // millisecond landed in one folder, the second copied over the first.
        var report = CreateFolder("Sales.Report", ("report.json", "0"));
        var snapshots = new List<string>();

        for (var version = 1; version <= 10; version++)
        {
            File.WriteAllText(Path.Combine(report, "report.json"), version.ToString());
            snapshots.Add(_service.CreateSnapshot(report));
        }

        Assert.Equal(10, snapshots.Distinct().Count());
        for (var i = 0; i < snapshots.Count; i++)
            Assert.Equal((i + 1).ToString(), File.ReadAllText(Path.Combine(snapshots[i], "report.json")));

        // Newest first, in the order they were taken.
        Assert.Equal(Enumerable.Reverse(snapshots), _service.ListSnapshots(report).Select(s => s.BackupPath));
    }

    [Fact]
    public void Snapshot_DoesNotFollowALinkOutOfTheReportFolder_AndRestoreLeavesItsTargetAlone()
    {
        var outside = CreateFolder("Outside", ("secret.txt", "not part of the report"));
        var report = CreateReportFolder();
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(report, "linked"), outside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return; // Creating links needs a privilege on Windows that this account does not have.
        }

        var snapshot = _service.CreateSnapshot(report);

        Assert.False(Directory.Exists(Path.Combine(snapshot, "linked")));
        Assert.Empty(Directory.GetFiles(snapshot, "secret.txt", SearchOption.AllDirectories));
        Assert.True(File.Exists(Path.Combine(snapshot, "StaticResources", "theme.json")));

        _service.Restore(snapshot, report);

        // Replacing the report folder removed the link, never what it pointed to.
        Assert.Equal("not part of the report", File.ReadAllText(Path.Combine(outside, "secret.txt")));
    }

    // ── Pruning ───────────────────────────────────────────────────────────────

    [Fact]
    public void CreateSnapshot_KeepsOnlyTheNewestSnapshots_AndTouchesNothingElse()
    {
        var report = CreateReportFolder();
        Directory.CreateDirectory(BackupsRoot);

        // 25 older snapshots of this report.
        for (var i = 0; i < 25; i++)
        {
            var old = Path.Combine(BackupsRoot, $"Sales.Report.20200101000000{i:000}");
            Directory.CreateDirectory(old);
            File.WriteAllText(Path.Combine(old, "_snapshot_manifest.json"), JsonSerializer.Serialize(new SnapshotInfo
            {
                BackupPath = old,
                OriginalPath = report,
                CreatedAtUtc = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(i)
            }));
        }

        // Things in the backups folder that are not snapshots of this report.
        var otherReport = Path.Combine(BackupsRoot, "Other.Report.20200101000000000");
        var noManifest = Path.Combine(BackupsRoot, "Sales.Report.20190101000000000");
        var notATimestamp = Path.Combine(BackupsRoot, "Sales.Report.keep-me");
        foreach (var dir in new[] { otherReport, noManifest, notATimestamp })
            Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(otherReport, "_snapshot_manifest.json"), "{}");
        File.WriteAllText(Path.Combine(notATimestamp, "_snapshot_manifest.json"), "{}");

        var newest = _service.CreateSnapshot(report);

        var remaining = _service.ListSnapshots(report);
        Assert.Equal(ReportSnapshotService.MaxSnapshotsPerReport, remaining.Count);
        Assert.Equal(newest, remaining[0].BackupPath);
        Assert.False(Directory.Exists(Path.Combine(BackupsRoot, "Sales.Report.20200101000000000")));
        Assert.True(Directory.Exists(Path.Combine(BackupsRoot, "Sales.Report.20200101000000024")));
        Assert.True(Directory.Exists(otherReport));
        Assert.True(Directory.Exists(noManifest));
        Assert.True(Directory.Exists(notATimestamp));
    }
}
