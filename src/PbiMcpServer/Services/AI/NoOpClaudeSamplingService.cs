using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.AI;

/// <summary>
/// No-op implementation of IClaudeSamplingService.
/// AI sampling cannot work during MCP tool calls due to circular dependency:
/// - Claude Desktop calls tool
/// - Tool calls sampling/createMessage back to Claude Desktop
/// - Claude Desktop is blocked waiting for tool response = DEADLOCK
/// 
/// All phases have rule-based fallback logic, so this no-op implementation
/// simply returns empty string, triggering the fallback path immediately.
/// </summary>
public class NoOpClaudeSamplingService : IClaudeSamplingService
{
    private readonly ILogger<NoOpClaudeSamplingService>? _logger;

    public NoOpClaudeSamplingService(ILogger<NoOpClaudeSamplingService>? logger = null)
    {
        _logger = logger;
    }

    public Task<string> RequestAnalysisAsync(
        string systemPrompt, 
        string userPrompt, 
        int timeoutSeconds = 15, 
        CancellationToken cancellationToken = default)
    {
        // AI sampling is disabled during tool calls (circular dependency causes deadlock)
        // Return empty string to trigger rule-based fallback in all phases
        _logger?.LogDebug("AI sampling disabled (circular dependency) - using rule-based analysis");
        return Task.FromResult(string.Empty);
    }
}





