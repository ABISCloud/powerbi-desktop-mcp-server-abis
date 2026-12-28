using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Services.AI;

/// <summary>
/// Abstraction for sending sampling requests over MCP transport.
/// Sequential operations - waits for Claude to complete analysis.
/// </summary>
public interface IMcpSamplingClient
{
    /// <summary>
    /// Sends a sampling request and awaits response.
    /// Sequential operation - waits for completion without artificial timeout.
    /// </summary>
    /// <param name="systemPrompt">System prompt for the AI</param>
    /// <param name="userPrompt">User prompt for the AI</param>
    /// <param name="maxTokens">Maximum tokens for the response</param>
    /// <param name="timeoutSeconds">Timeout in seconds (default 300 = 5 minutes, protects against hung connections only)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task<JsonElement> SendSamplingRequestAsync(string systemPrompt, string userPrompt, int maxTokens = 4096, int timeoutSeconds = 15, CancellationToken cancellationToken = default);
}
