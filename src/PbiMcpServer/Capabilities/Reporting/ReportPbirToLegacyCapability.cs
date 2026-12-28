using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Export;
using PbiMcpServer.Services.Reporting.Pbir;

namespace PbiMcpServer.Capabilities.Reporting;

/// <summary>
/// Converts a PBIR report into the single-file report.json layout, for programs that only read that one.
/// Reads the report and writes a separate file; the report itself is never changed, which is why this tool
/// is not behind REPORTING_CRUD_ENABLED.
/// </summary>
public sealed class ReportPbirToLegacyCapability : IModelIndependentCapability
{
    /// <summary>Largest report returned inline, in UTF-8 bytes.</summary>
    public const int MaxInlineBytes = 2 * 1024 * 1024;

    private readonly ReportPathResolver _reportPathResolver;
    private readonly FileLogger? _logger;

    public ReportPbirToLegacyCapability(ReportPathResolver reportPathResolver, FileLogger? logger = null)
    {
        _reportPathResolver = reportPathResolver ?? throw new ArgumentNullException(nameof(reportPathResolver));
        _logger = logger;
    }

    public string Name => "report.pbirToLegacy";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var input = parameters is { ValueKind: JsonValueKind.Object } given ? given : default;
        var explicitPath = ReadString(input, "reportPath");
        var outputPath = ReadString(input, "outputPath");
        var returnContent = ReadBool(input, "returnContent");
        var dryRun = ReadBool(input, "dryRun");

        var resolution = await _reportPathResolver.ResolveAsync(explicitPath, cancellationToken);
        if (!resolution.Success)
            return new { success = false, missingContext = true, message = resolution.AskUserPrompt };

        try
        {
            var location = PbirReportLocator.Locate(resolution.ResolvedPath!);
            if (explicitPath == null && ConvertedByAbis(location) is { } original) location = PbirReportLocator.Locate(original);

            ReportSourceReader.ThrowIfUnusable(location, resolution.ResolvedPath!);
            if (location.Format != ReportFormat.Pbir)
            {
                return new
                {
                    success = false,
                    errorCode = "NOT_PBIR",
                    error = "This report is not in the PBIR format, so there is nothing to convert.",
                    reportPath = location.LegacyReportPath ?? resolution.ResolvedPath
                };
            }

            var root = location.Root!;
            var writeFile = !dryRun && (outputPath != null || !returnContent);
            // Checked before the conversion, and in a dry run too: a refused path should be known early.
            var target = writeFile || outputPath != null
                ? ConvertedFile.ResolvePath(outputPath, root, "report.json", IsReportJson)
                : null;

            var result = PbirToLegacyConverter.Convert(root, cancellationToken);
            var inline = returnContent && !dryRun;
            if (inline && Encoding.UTF8.GetByteCount(PbirJson.ToCompactString(result.Report)) is var size and > MaxInlineBytes)
            {
                return new
                {
                    success = false,
                    errorCode = "CONTENT_TOO_LARGE",
                    error = $"The converted report has {size:N0} bytes; up to {MaxInlineBytes:N0} can be returned inline. Call again with outputPath and without returnContent."
                };
            }

            var fingerprint = PbirFingerprint.Compute(root);
            if (writeFile) await ConvertedFile.WriteAsync(target!, PbirJson.ToFileString(result.Report), cancellationToken);
            if (_logger != null)
                await _logger.LogInfoAsync($"report_pbir_to_legacy converted {result.Stats.Pages} pages from {root}", cancellationToken);

            return new
            {
                success = true,
                sourceReportRoot = root,
                outputPath = writeFile ? target : null,
                dryRun,
                fingerprint,
                stats = new
                {
                    pages = result.Stats.Pages,
                    visuals = result.Stats.Visuals,
                    groups = result.Stats.Groups,
                    visualsWithQuery = result.Stats.VisualsWithQuery,
                    distinctFieldRefs = result.Stats.DistinctFieldRefs
                },
                warnings = result.Warnings,
                content = inline ? result.Report : null
            };
        }
        catch (ReportSourceException ex)
        {
            return new { success = false, errorCode = ex.Code, error = ex.Message };
        }
        catch (OutputPathException ex)
        {
            return new { success = false, errorCode = ex.Code, error = ex.Message };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            if (_logger != null) await _logger.LogErrorAsync($"report_pbir_to_legacy failed: {ex.Message}", ex, cancellationToken);
            return new { success = false, errorCode = "CONVERSION_FAILED", error = ex.Message };
        }
    }

    /// <summary>
    /// For a PBIR report, an ABIS workspace points at the copy ABIS converted (_pbir-legacy/report.json).
    /// The manifest next to that copy names the report it came from.
    /// </summary>
    private static string? ConvertedByAbis(ReportLocation location)
    {
        if (location.Format != ReportFormat.Legacy || Path.GetFileName(location.Root) != "_pbir-legacy") return null;
        try
        {
            var manifest = PbirJson.Parse(File.ReadAllText(Path.Combine(location.Root!, "manifest.json"))) as JsonObject;
            return manifest?["sourceReportRoot"] is JsonValue value && value.TryGetValue<string>(out var root) && Directory.Exists(root) ? root : null;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsReportJson(string path) => PbirReportLocator.HasSections(path);

    private static string? ReadString(JsonElement input, string key)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(key, out var value) &&
           value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()
            : null;

    private static bool ReadBool(JsonElement input, string key)
        => input.ValueKind == JsonValueKind.Object && input.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.True;
}
