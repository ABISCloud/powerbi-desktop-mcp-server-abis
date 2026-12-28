using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.AI;

/// <summary>
/// Sends sampling requests via MCP to Claude Desktop and returns AI text.
/// </summary>
public class ClaudeSamplingService : IClaudeSamplingService
{
    private readonly IMcpSamplingClient _client;
    private readonly ILogger<ClaudeSamplingService>? _logger;

    public ClaudeSamplingService(IMcpSamplingClient client, ILogger<ClaudeSamplingService>? logger = null)
    {
        _client = client;
        _logger = logger;
    }

    public async Task<string> RequestAnalysisAsync(string systemPrompt, string userPrompt, int timeoutSeconds = 15, CancellationToken cancellationToken = default)
    {
        // #region agent log
        // #endregion
        
        var response = await _client.SendSamplingRequestAsync(systemPrompt, userPrompt, timeoutSeconds: timeoutSeconds, cancellationToken: cancellationToken);
        
        // #region agent log
        // #endregion

        // Try to extract text content from sampling response.
        if (response.TryGetProperty("message", out var messageElement) &&
            messageElement.TryGetProperty("content", out var contentElement) &&
            contentElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var c in contentElement.EnumerateArray())
            {
                if (c.TryGetProperty("text", out var textElement) && textElement.ValueKind == JsonValueKind.String)
                {
                    return textElement.GetString() ?? string.Empty;
                }
            }
        }

        _logger?.LogWarning("Unable to parse AI response; returning raw JSON");
        return response.ToString();
    }
}
