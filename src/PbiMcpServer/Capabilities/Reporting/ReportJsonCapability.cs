using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Reporting.Pbir;

namespace PbiMcpServer.Capabilities.Reporting;

/// <summary>
/// Reads the report with standalone-first path resolution. A PBIR report is returned in the report.json layout.
/// </summary>
public sealed class ReportJsonCapability : IModelIndependentCapability
{
    private readonly ReportPathResolver _reportPathResolver;
    private readonly FileLogger? _logger;

    public ReportJsonCapability(
        ReportPathResolver reportPathResolver,
        FileLogger? logger = null)
    {
        _reportPathResolver = reportPathResolver ?? throw new ArgumentNullException(nameof(reportPathResolver));
        _logger = logger;
    }

    public string Name => "model.reportJson";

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
            var root = doc.RootElement.Clone();

            if (_logger != null)
                await _logger.LogInfoAsync($"report_json read succeeded: {path}", cancellationToken);
            return new
            {
                success = true,
                reportPath = source.Path,
                sourceFormat = source.Format,
                warnings = source.Warnings,
                report = root
            };
        }
        catch (ReportSourceException ex)
        {
            return new { success = false, errorCode = ex.Code, error = ex.Message };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"report_json failed: {ex.Message}", ex, cancellationToken);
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
