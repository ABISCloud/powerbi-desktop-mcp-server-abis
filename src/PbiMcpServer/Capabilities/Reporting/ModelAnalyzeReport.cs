using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Reporting;
using PbiMcpServer.Services.Reporting.Pbir;

namespace PbiMcpServer.Capabilities.Reporting;

/// <summary>
/// Analyzes Power BI report pages and visuals directly from the report files (report.json or PBIR).
/// Does not require the ABIS TOON slice. Resolves the report path from the
/// explicit parameter, the active workspace context, or by asking the user.
/// </summary>
public sealed class ModelAnalyzeReport : IModelIndependentCapability
{
    private readonly ReportPathResolver _reportPathResolver;
    private readonly ReportJsonAnalyzer _analyzer;
    private readonly FileLogger? _logger;

    public ModelAnalyzeReport(
        ReportPathResolver reportPathResolver,
        ReportJsonAnalyzer analyzer,
        FileLogger? logger = null)
    {
        _reportPathResolver = reportPathResolver ?? throw new ArgumentNullException(nameof(reportPathResolver));
        _analyzer = analyzer ?? throw new ArgumentNullException(nameof(analyzer));
        _logger = logger;
    }

    public string Name => "model.analyzeReport";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var explicitPath = ReadString(parameters, "report_json_path") ?? ReadString(parameters, "reportPath");
        var detailLevel = ReadString(parameters, "detail_level") ?? "summary";
        var pageFilter = ReadString(parameters, "page_filter");

        var resolution = await _reportPathResolver.ResolveAsync(explicitPath, cancellationToken);

        if (!resolution.Success)
        {
            return new
            {
                success = false,
                missingContext = true,
                message = resolution.AskUserPrompt
            };
        }

        var path = resolution.ResolvedPath!;
        try
        {
            var source = await ReportSourceReader.ReadAsync(path, cancellationToken);
            var result = _analyzer.Analyze(source.Json, detailLevel, pageFilter);

            if (_logger != null)
                await _logger.LogInfoAsync($"[analyze_report_pages] Analyzed {result.PageCount} pages from {path}", cancellationToken);

            return new
            {
                success = true,
                reportPath = source.Path,
                sourceFormat = source.Format,
                warnings = source.Warnings,
                pageCount = result.PageCount,
                detailLevel = result.DetailLevel,
                pages = result.Pages,
                entityUsage = result.EntityUsage
            };
        }
        catch (ReportSourceException ex)
        {
            return new { success = false, errorCode = ex.Code, error = ex.Message };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"[analyze_report_pages] Failed: {ex.Message}", ex, cancellationToken);

            return new
            {
                success = false,
                error = ex.Message
            };
        }
    }

    private static string? ReadString(JsonElement? parameters, string key)
    {
        if (!parameters.HasValue || parameters.Value.ValueKind != JsonValueKind.Object)
            return null;
        if (!parameters.Value.TryGetProperty(key, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;
        return prop.GetString();
    }
}
