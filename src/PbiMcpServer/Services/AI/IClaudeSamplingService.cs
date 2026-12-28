using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Services.AI;

/// <summary>
/// Abstraction for sending analysis requests to Claude via MCP sampling.
/// Sequential operations - waits for Claude to complete analysis.
/// </summary>
public interface IClaudeSamplingService
{
    /// <summary>
    /// Requests an AI analysis given a system and user prompt.
    /// Sequential operation - waits for completion without artificial timeout.
    /// </summary>
    /// <param name="systemPrompt">System prompt for the AI</param>
    /// <param name="userPrompt">User prompt for the AI</param>
    /// <param name="timeoutSeconds">Timeout in seconds (default 15 = quick fallback to rule-based analysis)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task<string> RequestAnalysisAsync(string systemPrompt, string userPrompt, int timeoutSeconds = 300, CancellationToken cancellationToken = default);
}
