using System.Text.Json;
using System.Text.RegularExpressions;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Reporting.Write;

public sealed class SnapshotInfo
{
    public required string BackupPath { get; init; }
    public required string OriginalPath { get; init; }
    public required DateTime CreatedAtUtc { get; init; }
}

/// <summary>
/// Backs up and restores an entire *.Report folder (not just report.json) before/after a write,
/// since the artifact is a folder (StaticResources, CachedFiles, etc.), not a single file.
///
/// This service copies a whole folder and, on restore, replaces one. The folder comes from a tool
/// argument, so it only ever works on a Power BI project report folder ("&lt;Name&gt;.Report"). Any other
/// folder is refused: a wrong path must not snapshot or replace, say, a Documents folder.
/// </summary>
public sealed class ReportSnapshotService
{
    private const string ManifestFileName = "_snapshot_manifest.json";
    private const string BackupsFolderName = "_report_write_backups";
    private const string ReportFolderSuffix = ".Report";
    private const string ReportFileName = "report.json";

    /// <summary>Snapshots kept per report folder. Older ones are removed after each new snapshot.</summary>
    public const int MaxSnapshotsPerReport = 20;

    /// <summary>Text for error messages: what a caller should pass instead.</summary>
    public const string ReportFolderGuidance =
        "Pass the path to report.json directly inside a Power BI project report folder, " +
        "for example C:\\Projects\\Sales.Report\\report.json.";

    private static readonly Regex SnapshotTimestamp = new(@"^[0-9]{17}$", RegexOptions.CultureInvariant);

    private readonly FileLogger? _logger;

    public ReportSnapshotService(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>True when the folder is named "&lt;Name&gt;.Report".</summary>
    public static bool IsReportFolder(string? folderPath)
    {
        return TryGetFullPath(folderPath, out var fullPath) && HasReportFolderName(fullPath);
    }

    /// <summary>
    /// Resolves the report folder for a report.json path. Succeeds only when the file is named
    /// report.json and sits directly inside a "&lt;Name&gt;.Report" folder.
    /// </summary>
    public static bool TryGetReportFolder(string? reportJsonPath, out string reportFolderPath)
    {
        reportFolderPath = string.Empty;

        if (!TryGetFullPath(reportJsonPath, out var fullPath) ||
            !string.Equals(Path.GetFileName(fullPath), ReportFileName, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var folder = Path.GetDirectoryName(fullPath);
        if (folder == null || !HasReportFolderName(folder))
        {
            return false;
        }

        reportFolderPath = folder;
        return true;
    }

    public string CreateSnapshot(string reportFolderPath)
    {
        reportFolderPath = RequireReportFolder(reportFolderPath);

        if (!Directory.Exists(reportFolderPath))
        {
            throw new DirectoryNotFoundException($"Report folder not found: {reportFolderPath}");
        }

        var backupsRoot = GetBackupsRoot(reportFolderPath);
        Directory.CreateDirectory(backupsRoot);

        // The name carries a millisecond timestamp. Two snapshots within the same millisecond must not
        // share a folder (the second would be copied over the first), so step forward to a free name.
        var stamp = DateTime.UtcNow;
        string backupPath;
        do
        {
            var timestamp = stamp.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
            backupPath = Path.Combine(backupsRoot, $"{Path.GetFileName(reportFolderPath)}.{timestamp}");
            stamp = stamp.AddMilliseconds(1);
        }
        while (Directory.Exists(backupPath));

        CopyDirectory(reportFolderPath, backupPath);

        var manifest = new SnapshotInfo
        {
            BackupPath = backupPath,
            OriginalPath = reportFolderPath,
            CreatedAtUtc = DateTime.UtcNow
        };
        File.WriteAllText(Path.Combine(backupPath, ManifestFileName), JsonSerializer.Serialize(manifest));

        PruneSnapshots(reportFolderPath);

        return backupPath;
    }

    /// <summary>
    /// Replaces the report folder with a snapshot. The snapshot is first copied to a staging folder
    /// next to the report; the report folder is only swapped out once that copy is complete. If any
    /// step fails, the report folder is left as it was.
    /// </summary>
    public void Restore(string backupPath, string reportFolderPath)
    {
        reportFolderPath = RequireReportFolder(reportFolderPath);

        if (!Directory.Exists(backupPath))
        {
            throw new DirectoryNotFoundException($"Backup folder not found: {backupPath}");
        }

        if (!IsSnapshotOf(backupPath, reportFolderPath))
        {
            throw new InvalidOperationException(
                $"Refusing to restore: '{backupPath}' is not a snapshot of '{reportFolderPath}'.");
        }

        var manifestPath = Path.Combine(backupPath, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            throw new InvalidOperationException($"Backup folder is missing its manifest file, refusing to restore from an unverified folder: {backupPath}");
        }

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var stagingPath = $"{reportFolderPath}.restoring-{suffix}";
        var retiredPath = $"{reportFolderPath}.replaced-{suffix}";

        try
        {
            CopyDirectory(backupPath, stagingPath, skipFiles: new[] { ManifestFileName });
        }
        catch
        {
            TryDeleteDirectory(stagingPath);
            throw;
        }

        var hadOriginal = Directory.Exists(reportFolderPath);
        try
        {
            if (hadOriginal)
            {
                Directory.Move(reportFolderPath, retiredPath);
            }

            Directory.Move(stagingPath, reportFolderPath);
        }
        catch
        {
            // Put the original back if it was already moved aside.
            if (hadOriginal && !Directory.Exists(reportFolderPath) && Directory.Exists(retiredPath))
            {
                Directory.Move(retiredPath, reportFolderPath);
            }

            TryDeleteDirectory(stagingPath);
            throw;
        }

        if (hadOriginal)
        {
            // The restored report is already in place; a leftover copy of the old one is only clutter.
            TryDeleteDirectory(retiredPath);
        }
    }

    public IReadOnlyList<SnapshotInfo> ListSnapshots(string reportFolderPath)
    {
        if (!IsReportFolder(reportFolderPath))
        {
            return Array.Empty<SnapshotInfo>();
        }

        reportFolderPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(reportFolderPath));

        var snapshots = new List<SnapshotInfo>();
        foreach (var dir in EnumerateSnapshotDirectories(reportFolderPath))
        {
            try
            {
                var manifest = JsonSerializer.Deserialize<SnapshotInfo>(File.ReadAllText(Path.Combine(dir, ManifestFileName)));
                if (manifest != null)
                {
                    // Report where the snapshot actually is, not what the manifest file claims.
                    snapshots.Add(new SnapshotInfo
                    {
                        BackupPath = dir,
                        OriginalPath = reportFolderPath,
                        CreatedAtUtc = manifest.CreatedAtUtc
                    });
                }
            }
            catch (JsonException)
            {
                // Skip unreadable/corrupt manifest rather than failing the whole listing.
            }
        }

        return snapshots.OrderByDescending(s => s.CreatedAtUtc).ToList();
    }

    private static bool TryGetFullPath(string? path, out string fullPath)
    {
        fullPath = string.Empty;
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            fullPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim()));
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static bool HasReportFolderName(string fullFolderPath)
    {
        var name = Path.GetFileName(fullFolderPath);
        return name.Length > ReportFolderSuffix.Length &&
               name.EndsWith(ReportFolderSuffix, StringComparison.OrdinalIgnoreCase);
    }

    private static string RequireReportFolder(string reportFolderPath)
    {
        if (!TryGetFullPath(reportFolderPath, out var fullPath) || !HasReportFolderName(fullPath))
        {
            throw new InvalidOperationException(
                $"'{reportFolderPath}' is not a Power BI project report folder (a folder named <Name>.Report). " +
                ReportFolderGuidance);
        }

        return fullPath;
    }

    private static string GetBackupsRoot(string reportFolderPath)
    {
        var parentDir = Path.GetDirectoryName(reportFolderPath)
            ?? throw new InvalidOperationException($"Could not determine parent directory of {reportFolderPath}");
        return Path.Combine(parentDir, BackupsFolderName);
    }

    /// <summary>
    /// Snapshot folders of exactly this report, newest first: "&lt;backups&gt;/&lt;Name&gt;.Report.&lt;17-digit timestamp&gt;"
    /// with a manifest inside. Anything else in the backups folder is not ours and is never touched.
    /// </summary>
    private static List<string> EnumerateSnapshotDirectories(string reportFolderPath)
    {
        var backupsRoot = GetBackupsRoot(reportFolderPath);
        if (!Directory.Exists(backupsRoot))
        {
            return new List<string>();
        }

        var prefix = Path.GetFileName(reportFolderPath) + ".";
        return Directory.GetDirectories(backupsRoot)
            .Where(dir =>
            {
                var name = Path.GetFileName(dir);
                return name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                       SnapshotTimestamp.IsMatch(name[prefix.Length..]) &&
                       File.Exists(Path.Combine(dir, ManifestFileName));
            })
            .OrderByDescending(dir => Path.GetFileName(dir)[prefix.Length..], StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsSnapshotOf(string backupPath, string reportFolderPath)
    {
        if (!TryGetFullPath(backupPath, out var fullBackupPath))
        {
            return false;
        }

        return EnumerateSnapshotDirectories(reportFolderPath)
            .Any(dir => string.Equals(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir)), fullBackupPath, StringComparison.OrdinalIgnoreCase));
    }

    private void PruneSnapshots(string reportFolderPath)
    {
        foreach (var stale in EnumerateSnapshotDirectories(reportFolderPath).Skip(MaxSnapshotsPerReport))
        {
            try
            {
                Directory.Delete(stale, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // An old snapshot that cannot be removed is clutter, not a reason to fail the write.
                _ = _logger?.LogWarningAsync($"Could not remove old report snapshot '{stale}': {ex.Message}");
            }
        }
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _ = _logger?.LogWarningAsync($"Could not remove temporary folder '{path}': {ex.Message}");
        }
    }

    private static void CopyDirectory(string sourceDir, string destinationDir, IReadOnlyCollection<string>? skipFiles = null)
    {
        Directory.CreateDirectory(destinationDir);

        foreach (var file in Directory.GetFiles(sourceDir))
        {
            var fileName = Path.GetFileName(file);
            if (skipFiles != null && skipFiles.Contains(fileName))
            {
                continue;
            }

            File.Copy(file, Path.Combine(destinationDir, fileName), overwrite: true);
        }

        foreach (var subDir in Directory.GetDirectories(sourceDir))
        {
            // Do not follow junctions or symbolic links out of the report folder. LinkTarget is only
            // set for real links. The reparse-point attribute alone is not enough to go by: folders
            // synced by OneDrive can carry it too, and skipping those would leave the snapshot incomplete.
            if (new DirectoryInfo(subDir).LinkTarget != null)
            {
                continue;
            }

            var subDirName = Path.GetFileName(subDir);
            CopyDirectory(subDir, Path.Combine(destinationDir, subDirName), skipFiles);
        }
    }
}
