namespace PbiMcpServer.Services.Reporting.Pbir;

/// <param name="Json">The report in the report.json layout, whichever format it is stored in.</param>
/// <param name="Path">The file that was read, or the report folder for a PBIR report.</param>
/// <param name="Format">"legacy" or "pbir".</param>
public sealed record ReportSource(string Json, string Path, string Format, IReadOnlyList<string> Warnings);

/// <summary>Reads a report for the read-only report tools, so that they work the same on both formats.</summary>
public static class ReportSourceReader
{
    public const string LegacyFormat = "legacy";
    public const string PbirFormat = "pbir";

    /// <exception cref="ReportSourceException">There is no readable report at the path.</exception>
    public static async Task<ReportSource> ReadAsync(string path, CancellationToken cancellationToken = default)
    {
        var location = PbirReportLocator.Locate(path);
        ThrowIfUnusable(location, path);

        if (location.Format == ReportFormat.Pbir)
        {
            var result = PbirToLegacyConverter.Convert(location.Root!, cancellationToken);
            return new ReportSource(
                PbirJson.ToCompactString(result.Report), location.Root!, PbirFormat, WithCopyNote(location, result.Warnings));
        }

        // A JSON file without pages is passed on as it is; the tools have always read whatever they were given.
        var file = location.LegacyReportPath ?? path;
        return new ReportSource(
            await File.ReadAllTextAsync(file, cancellationToken), file, LegacyFormat, WithCopyNote(location, Array.Empty<string>()));
    }

    public static void ThrowIfUnusable(ReportLocation location, string path)
    {
        switch (location.Format)
        {
            case ReportFormat.Ambiguous:
                throw new ReportSourceException(
                    ReportSourceException.FormatAmbiguous,
                    $"The report folder holds both report.json and a definition folder (PBIR), so it is unclear which one is current: {location.Root}. " +
                    "Ask the user which one Power BI Desktop saves to, and have them move the other one out of the folder.");
            case ReportFormat.PbirIncomplete:
                throw new ReportSourceException(
                    ReportSourceException.PbirIncomplete,
                    $"The report is in the PBIR format, but this file is missing: {Path.Combine(location.Root!, "definition", "pages", "pages.json")}");
            case ReportFormat.Unknown when !File.Exists(path):
                throw new ReportSourceException(
                    ReportSourceException.FormatUnknown,
                    $"No report found at path: {path}. Pass report.json, the <Name>.Report folder or the .pbip file.");
        }
    }

    private static IReadOnlyList<string> WithCopyNote(ReportLocation location, IReadOnlyList<string> warnings)
        => location.IgnoredReportCopy == null
            ? warnings
            : warnings.Prepend(
                $"Ignored {location.IgnoredReportCopy}: Power BI Desktop does not save there. Read the report named by the .pbip file instead: {location.Root}").ToList();
}
