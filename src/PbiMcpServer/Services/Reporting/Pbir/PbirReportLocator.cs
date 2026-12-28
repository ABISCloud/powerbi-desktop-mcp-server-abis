using System.Text.Json;
using System.Text.Json.Nodes;

namespace PbiMcpServer.Services.Reporting.Pbir;

public enum ReportFormat
{
    /// <summary>No report found at the given path.</summary>
    Unknown,

    /// <summary>One report.json with sections[].</summary>
    Legacy,

    /// <summary>Enhanced report format: a definition folder with one folder per page and per visual.</summary>
    Pbir,

    /// <summary>A definition folder without definition/pages/pages.json.</summary>
    PbirIncomplete,

    /// <summary>Both layouts in one folder. Which one is current cannot be told from the files.</summary>
    Ambiguous
}

public sealed class ReportLocation
{
    /// <summary>The &lt;Name&gt;.Report folder, or the folder that holds a legacy report.json. Null when nothing was found.</summary>
    public string? Root { get; init; }

    public ReportFormat Format { get; init; }

    /// <summary>The legacy report.json (Legacy and Ambiguous only).</summary>
    public string? LegacyReportPath { get; init; }

    /// <summary>
    /// A report.json next to the .pbip. Power BI Desktop never saves there, so it is a copy that goes
    /// stale; the report named by the .pbip is used instead.
    /// </summary>
    public string? IgnoredReportCopy { get; init; }
}

/// <summary>
/// Turns any path a caller may have for a report into the report folder, and detects its format:
/// the .pbip, the project folder, the &lt;Name&gt;.Report folder, anything inside its definition folder,
/// definition.pbir, or a report.json path that may no longer exist.
///
/// definition.pbir is NOT a format marker: Power BI Desktop writes it for both formats. Only the
/// definition folder tells them apart.
///
/// The rules are shared with ABIS Desktop (packages/powerbi-analysis/src/pbir). Change both together.
/// </summary>
public static class PbirReportLocator
{
    private const string LegacyFileName = "report.json";
    private const string DefinitionFolderName = "definition";

    public static ReportLocation Locate(string input)
    {
        string path;
        try
        {
            path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(input.Trim()));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return new ReportLocation { Format = ReportFormat.Unknown };
        }

        string? root;
        string? ignoredCopy = null;

        if (File.Exists(path))
        {
            var name = Path.GetFileName(path);
            var folder = Path.GetDirectoryName(path)!;

            if (HasExtension(name, ".pbip"))
            {
                root = ReportRootFromPbip(path);
            }
            else if (Same(name, "definition.pbir"))
            {
                root = folder;
            }
            else if (FindDefinitionOwner(folder) is { } owner)
            {
                // Any file inside definition/, including definition/report.json, which holds only
                // report-level settings and no pages.
                root = owner;
            }
            else if (Same(name, LegacyFileName))
            {
                var projectRoot = ReportRootOfProjectFolder(folder);
                ignoredCopy = projectRoot != null ? path : null;
                root = projectRoot ?? folder;
            }
            else
            {
                // Any other JSON file, for example an exported layout. Judge the file itself.
                return HasSections(path)
                    ? new ReportLocation { Root = folder, Format = ReportFormat.Legacy, LegacyReportPath = path }
                    : new ReportLocation { Root = folder, Format = ReportFormat.Unknown };
            }
        }
        else if (Directory.Exists(path))
        {
            var projectRoot = ReportRootOfProjectFolder(path);
            var copy = Path.Combine(path, LegacyFileName);
            ignoredCopy = projectRoot != null && File.Exists(copy) ? copy : null;
            root = projectRoot ?? ReportRootFromFolder(path);
        }
        else if (Same(Path.GetFileName(path), LegacyFileName) && Path.GetDirectoryName(path) is { } parent && Directory.Exists(parent))
        {
            // A known legacy path whose file is gone: Desktop removes report.json when it converts.
            root = ReportRootOfProjectFolder(parent) ?? parent;
        }
        else
        {
            root = null;
        }

        if (root == null || !Directory.Exists(root))
        {
            return new ReportLocation { Format = ReportFormat.Unknown };
        }

        var format = DetectFormat(root);
        return new ReportLocation
        {
            Root = root,
            Format = format,
            LegacyReportPath = format is ReportFormat.Legacy or ReportFormat.Ambiguous ? Path.Combine(root, LegacyFileName) : null,
            IgnoredReportCopy = ignoredCopy
        };
    }

    /// <summary>Format of a report folder. Checked on every call: a report can change format in either direction.</summary>
    public static ReportFormat DetectFormat(string root)
    {
        var hasLegacyFile = File.Exists(Path.Combine(root, LegacyFileName));
        var hasDefinition = Directory.Exists(Path.Combine(root, DefinitionFolderName));

        if (hasLegacyFile && hasDefinition) return ReportFormat.Ambiguous;
        if (File.Exists(Path.Combine(root, DefinitionFolderName, "pages", "pages.json"))) return ReportFormat.Pbir;
        if (hasDefinition) return ReportFormat.PbirIncomplete;
        return hasLegacyFile ? ReportFormat.Legacy : ReportFormat.Unknown;
    }

    private static string? ReportRootFromPbip(string pbipPath)
    {
        var folder = Path.GetDirectoryName(pbipPath)!;
        if (ReadJson(pbipPath) is JsonObject pbip && pbip["artifacts"] is JsonArray artifacts)
        {
            foreach (var artifact in artifacts)
            {
                if (artifact is JsonObject item && item["report"] is JsonObject report &&
                    report["path"] is JsonValue value && value.TryGetValue<string>(out var relative))
                {
                    return Path.GetFullPath(Path.Combine(folder, relative));
                }
            }
        }

        var sibling = Path.Combine(folder, Path.GetFileNameWithoutExtension(pbipPath) + ".Report");
        return Directory.Exists(sibling) ? sibling : null;
    }

    /// <summary>The report named by the folder's only .pbip, when the folder is a project and not itself a report.</summary>
    private static string? ReportRootOfProjectFolder(string folder)
    {
        if (File.Exists(Path.Combine(folder, "definition.pbir")) || Directory.Exists(Path.Combine(folder, DefinitionFolderName)))
        {
            return null;
        }

        var projects = Entries(folder, files: true, ".pbip");
        if (projects.Length != 1) return null;

        var root = ReportRootFromPbip(projects[0]);
        return root != null && Directory.Exists(root) && !Same(root, folder) ? root : null;
    }

    private static string? ReportRootFromFolder(string folder)
    {
        if (FindDefinitionOwner(folder) is { } owner) return owner;
        if (DetectFormat(folder) != ReportFormat.Unknown || File.Exists(Path.Combine(folder, "definition.pbir"))) return folder;

        var reports = Entries(folder, files: false, ".Report");
        return reports.Length == 1 ? reports[0] : null;
    }

    /// <summary>For a folder that is, or lies inside, a report's definition folder: the report folder.</summary>
    private static string? FindDefinitionOwner(string folder)
    {
        // definition/pages/<page>/visuals/<visual> is the deepest folder PBIR has.
        var current = folder;
        for (var depth = 0; depth < 5 && current != null; depth++)
        {
            var parent = Path.GetDirectoryName(current);
            if (parent != null && Same(Path.GetFileName(current), DefinitionFolderName) &&
                (Directory.Exists(Path.Combine(current, "pages")) || File.Exists(Path.Combine(parent, "definition.pbir"))))
            {
                return parent;
            }

            current = parent;
        }

        return null;
    }

    private static string[] Entries(string folder, bool files, string extension)
    {
        try
        {
            var entries = files ? Directory.GetFiles(folder) : Directory.GetDirectories(folder);
            return entries.Where(entry => HasExtension(entry, extension)).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }

    /// <summary>True when the file is a report in the report.json layout.</summary>
    public static bool HasSections(string path) => ReadJson(path) is JsonObject report && report["sections"] is JsonArray;

    private static JsonNode? ReadJson(string path)
    {
        try
        {
            return PbirJson.Parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool HasExtension(string path, string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
