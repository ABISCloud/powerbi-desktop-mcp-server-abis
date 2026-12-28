using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Reporting.Write;

namespace PbiMcpServer.Capabilities.Reporting.Write;

/// <summary>
/// Restores the most recent (or a named) whole-*.Report-folder snapshot created by report_write_page.
/// Gated behind REPORTING_CRUD_ENABLED, same as report_write_page.
/// </summary>
public sealed class ReportRollback : IModelIndependentCapability
{
    private readonly ReportPathResolver _reportPathResolver;
    private readonly ReportSnapshotService _snapshotService;
    private readonly DesktopReportLockDetector _lockDetector;
    private readonly FileLogger? _logger;

    public ReportRollback(
        ReportPathResolver reportPathResolver,
        ReportSnapshotService snapshotService,
        DesktopReportLockDetector lockDetector,
        FileLogger? logger = null)
    {
        _reportPathResolver = reportPathResolver;
        _snapshotService = snapshotService;
        _lockDetector = lockDetector;
        _logger = logger;
    }

    public string Name => "report.rollback";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        if (!Infrastructure.Configuration.ReportingFeatureFlags.FromEnvironment().ReportingCrudEnabled)
        {
            return Error("FeatureDisabled", "report_rollback is disabled.", "Set REPORTING_CRUD_ENABLED=true to enable this tool.");
        }

        var root = parameters ?? default;
        var explicitPath = ReadString(root, "reportPath") ?? ReadString(root, "report_json_path");
        var snapshotId = ReadString(root, "snapshotId");
        var force = ReadBool(root, "force", false);

        var resolution = await _reportPathResolver.ResolveAsync(explicitPath, cancellationToken);
        if (!resolution.Success)
        {
            return new { success = false, missingContext = true, message = resolution.AskUserPrompt };
        }

        var reportJsonPath = resolution.ResolvedPath!;

        // Snapshot and rollback copy and replace the whole containing folder, so the path must be
        // report.json directly inside a <Name>.Report folder and nothing else.
        if (!ReportSnapshotService.TryGetReportFolder(reportJsonPath, out var reportFolderPath))
        {
            return Error(
                "NotAReportFolder",
                $"'{reportJsonPath}' is not report.json inside a Power BI project report folder (<Name>.Report).",
                ReportSnapshotService.ReportFolderGuidance);
        }

        if (_lockDetector.IsReportJsonLocked(reportJsonPath) && !force)
        {
            return Error(
                "ReportOpenInDesktop",
                "report.json is currently open (likely in Power BI Desktop) and cannot be safely restored.",
                "Close the report in Power BI Desktop, then retry. Pass force:true to override (not recommended).");
        }

        var snapshots = _snapshotService.ListSnapshots(reportFolderPath);
        var target = string.IsNullOrWhiteSpace(snapshotId)
            ? snapshots.FirstOrDefault()
            : snapshots.FirstOrDefault(s => string.Equals(s.BackupPath, snapshotId, StringComparison.OrdinalIgnoreCase)
                                             || s.BackupPath.EndsWith(snapshotId, StringComparison.OrdinalIgnoreCase));

        if (target == null)
        {
            return Error(
                "NoSnapshotFound",
                snapshots.Count == 0
                    ? "No snapshots exist for this report."
                    : $"No snapshot matched snapshotId '{snapshotId}'.",
                "Call report_write_page at least once to create a snapshot, or check snapshotId.");
        }

        // Every snapshot holds a report.json report. If Desktop has converted the report to PBIR since then,
        // restoring would delete that newer definition folder for good.
        if (!force && Directory.Exists(Path.Combine(reportFolderPath, "definition")) && !Directory.Exists(Path.Combine(target.BackupPath, "definition")))
        {
            return Error(
                "ReportFormatChanged",
                "The report was converted to the PBIR format after this snapshot was made. Restoring would delete the current report, including every change made since.",
                "Ask the user first. To restore the old report anyway, copy the report folder somewhere safe and pass force:true.");
        }

        try
        {
            _snapshotService.Restore(target.BackupPath, reportFolderPath);
        }
        catch (Exception ex)
        {
            return Error("RestoreFailed", $"Failed to restore snapshot: {ex.Message}", $"The snapshot remains at {target.BackupPath} for manual recovery.");
        }

        if (_logger != null)
        {
            await _logger.LogInfoAsync($"report_rollback restored {reportFolderPath} from {target.BackupPath}", cancellationToken);
        }

        return new
        {
            success = true,
            restoredFrom = target.BackupPath,
            reportPath = reportJsonPath
        };
    }

    private static object ErrorEnvelope(string code, string message, string nextStep)
        => new { code, message, nextStep };

    private static object Error(string code, string message, string nextStep)
        => new { success = false, error = ErrorEnvelope(code, message, nextStep) };

    private static string? ReadString(JsonElement parameters, string key)
    {
        if (parameters.ValueKind != JsonValueKind.Object)
            return null;
        if (!parameters.TryGetProperty(key, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;
        return prop.GetString();
    }

    private static bool ReadBool(JsonElement parameters, string key, bool defaultValue)
    {
        if (parameters.ValueKind != JsonValueKind.Object)
            return defaultValue;
        if (!parameters.TryGetProperty(key, out var prop) || prop.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            return defaultValue;
        return prop.GetBoolean();
    }
}
