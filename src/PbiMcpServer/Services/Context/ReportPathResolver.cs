using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Services.Context;

public sealed class PathResolutionResult
{
    public string? ResolvedPath { get; init; }
    public bool Success => !string.IsNullOrWhiteSpace(ResolvedPath);
    public string? ErrorMessage { get; init; }
    public bool ShouldAskUser { get; init; }
    public string? AskUserPrompt { get; init; }
}

/// <summary>
/// Resolves report.json path from explicit input or current workspace context.
/// </summary>
public sealed class ReportPathResolver
{
    private readonly CurrentWorkspaceService? _workspaceService;

    public ReportPathResolver(CurrentWorkspaceService? workspaceService)
    {
        _workspaceService = workspaceService;
    }

    public async Task<PathResolutionResult> ResolveAsync(
        string? explicitPath,
        CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(explicitPath))
        {
            return new PathResolutionResult
            {
                ResolvedPath = explicitPath.Trim()
            };
        }

        if (_workspaceService != null)
        {
            try
            {
                var context = await _workspaceService.GetFullContextAsync(cancellationToken);
                if (!string.IsNullOrWhiteSpace(context.ReportPath))
                {
                    return new PathResolutionResult
                    {
                        ResolvedPath = context.ReportPath
                    };
                }
            }
            catch
            {
                // Fall through to structured ask-user response.
            }
        }

        return new PathResolutionResult
        {
            ShouldAskUser = true,
            AskUserPrompt =
                "Could not auto-resolve the Power BI report path from the active workspace. " +
                "Please provide the full path to your report.json file " +
                "(e.g. C:\\Users\\...\\MyReport.Report\\report.json) and call this tool again " +
                "with the 'reportPath' parameter."
        };
    }
}
