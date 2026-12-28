using System.Text.Json;

namespace PbiMcpServer.Services.Telemetry;

public sealed class DeprecatedToolTelemetryService
{
    private readonly string _directory;
    private readonly object _lock = new();

    public DeprecatedToolTelemetryService(string? basePath = null)
    {
        var appData = basePath ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _directory = Path.Combine(appData, "PbiMcpServer", "telemetry", "deprecated-tools");
        Directory.CreateDirectory(_directory);
    }

    public void RecordDeprecatedCall(string toolName, string? callerAgent)
    {
        var payload = new
        {
            timestamp = DateTime.UtcNow.ToString("O"),
            toolName,
            callerAgent = string.IsNullOrWhiteSpace(callerAgent) ? "unknown" : callerAgent
        };
        var line = JsonSerializer.Serialize(payload);
        var file = Path.Combine(_directory, $"deprecated-tools-{DateTime.UtcNow:yyyy-MM-dd}.jsonl");
        lock (_lock)
        {
            File.AppendAllText(file, line + Environment.NewLine);
        }
    }
}
