using System;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Reporting.Pbir;

namespace PbiMcpServer.Capabilities.Reporting;

/// <summary>
/// Decodes a report (report.json or PBIR) into a compact page/visual summary.
/// </summary>
public sealed class ReportDecodeCapability : IModelIndependentCapability
{
    private readonly ReportPathResolver _reportPathResolver;
    private readonly FileLogger? _logger;

    public ReportDecodeCapability(
        ReportPathResolver reportPathResolver,
        FileLogger? logger = null)
    {
        _reportPathResolver = reportPathResolver ?? throw new ArgumentNullException(nameof(reportPathResolver));
        _logger = logger;
    }

    public string Name => "model.reportDecode";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var explicitPath = ReadString(parameters, "reportPath") ?? ReadString(parameters, "report_json_path");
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
            using var doc = JsonDocument.Parse(source.Json);
            var root = doc.RootElement;

            var sections = root.TryGetProperty("sections", out var sectionsEl) &&
                           sectionsEl.ValueKind == JsonValueKind.Array
                ? sectionsEl.EnumerateArray().ToList()
                : new System.Collections.Generic.List<JsonElement>();

            var pages = sections.Select(section =>
            {
                var displayName = section.TryGetProperty("displayName", out var displayNameEl) && displayNameEl.ValueKind == JsonValueKind.String
                    ? displayNameEl.GetString()
                    : null;
                var name = section.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                    ? nameEl.GetString()
                    : null;

                var visualContainers = section.TryGetProperty("visualContainers", out var visualsEl) &&
                                       visualsEl.ValueKind == JsonValueKind.Array
                    ? visualsEl.GetArrayLength()
                    : 0;

                return new
                {
                    pageId = name,
                    pageName = displayName ?? name,
                    visualCount = visualContainers
                };
            }).ToList();

            if (_logger != null)
                await _logger.LogInfoAsync($"report_decode succeeded: {path}", cancellationToken);

            return new
            {
                success = true,
                reportPath = source.Path,
                sourceFormat = source.Format,
                warnings = source.Warnings,
                pageCount = pages.Count,
                pages
            };
        }
        catch (ReportSourceException ex)
        {
            return new { success = false, errorCode = ex.Code, error = ex.Message };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"report_decode failed: {ex.Message}", ex, cancellationToken);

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
