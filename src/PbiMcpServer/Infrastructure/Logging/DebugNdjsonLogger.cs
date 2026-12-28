using System.Text.Json;
using System.IO;

namespace PbiMcpServer.Infrastructure.Logging;

internal static class DebugNdjsonLogger
{
    private static readonly string LogPath = Path.Combine(Path.GetTempPath(), "PbiMcpServer", ".cursor", "debug.log");

    public static void Log(string runId, string hypothesisId, string location, string message, object? data)
    {
        // Only write debug logs if explicitly enabled via environment variable
        var enableDebugLogs = Environment.GetEnvironmentVariable("PBI_MCP_DEBUG_LOGS");
        if (enableDebugLogs?.Equals("true", StringComparison.OrdinalIgnoreCase) != true)
        {
            return;
        }

        try
        {
            var logDir = Path.GetDirectoryName(LogPath);
            if (!string.IsNullOrEmpty(logDir) && !Directory.Exists(logDir))
            {
                Directory.CreateDirectory(logDir);
            }

            var payload = new
            {
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                sessionId = "debug-session",
                runId,
                hypothesisId,
                location,
                message,
                data
            };

            var line = JsonSerializer.Serialize(payload);
            File.AppendAllText(LogPath, line + Environment.NewLine);
        }
        catch
        {
            // Silently ignore debug log failures - don't crash the server
        }
    }
}
