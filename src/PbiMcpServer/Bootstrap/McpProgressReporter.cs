using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Bootstrap;

/// <summary>
/// MCP progress reporter that sends notifications/progress messages to the client.
/// Implements MCP specification for progress notifications.
/// 
/// Per MCP spec:
/// - progressToken: Token from the original request's _meta.progressToken
/// - progress: Current progress value (must increase with each call)
/// - total: Optional total value (can be floating-point)
/// - message: Optional human-readable progress message
/// </summary>
public class McpProgressReporter : IProgressReporter
{
    private static readonly JsonSerializerOptions NotificationSerializeOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    private readonly TextWriter _output;
    private readonly object _writeLock;
    private readonly string _progressToken;
    private readonly FileLogger? _logger;
    private double _lastProgress;

    /// <summary>
    /// Creates a new MCP progress reporter.
    /// </summary>
    /// <param name="output">Output writer for sending notifications</param>
    /// <param name="writeLock">Lock object for thread-safe writes</param>
    /// <param name="progressToken">Progress token from the request's _meta.progressToken</param>
    /// <param name="logger">Optional logger for debugging</param>
    public McpProgressReporter(TextWriter output, object writeLock, string progressToken, FileLogger? logger = null)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
        _writeLock = writeLock ?? throw new ArgumentNullException(nameof(writeLock));
        _progressToken = progressToken ?? throw new ArgumentNullException(nameof(progressToken));
        _logger = logger;
        _lastProgress = -1;
    }

    /// <inheritdoc />
    public bool IsEnabled => true;

    /// <inheritdoc />
    public async Task ReportProgressAsync(
        double progress, 
        double? total = null, 
        string? message = null,
        CancellationToken cancellationToken = default)
    {
        // MCP spec requires progress to always increase
        if (progress <= _lastProgress)
        {
            progress = _lastProgress + 0.1;
        }
        _lastProgress = progress;

        var notification = new
        {
            jsonrpc = "2.0",
            method = "notifications/progress",
            @params = new
            {
                progressToken = _progressToken,
                progress = progress,
                total = total,
                message = message
            }
        };

        var json = JsonSerializer.Serialize(notification, NotificationSerializeOptions);

        lock (_writeLock)
        {
            _output.WriteLine(json);
            _output.Flush();
        }

        if (_logger != null)
        {
            await _logger.LogDebugAsync(
                $"[PROGRESS] token={_progressToken} progress={progress} total={total} message={message}",
                cancellationToken);
        }
    }

    /// <inheritdoc />
    public async Task ReportPhaseStartAsync(
        int phaseNumber,
        string phaseName,
        int totalPhases,
        CancellationToken cancellationToken = default)
    {
        var progress = phaseNumber;
        var total = totalPhases;
        var message = $"Phase {phaseNumber}/{totalPhases}: {phaseName} - Starting...";

        await ReportProgressAsync(progress, total, message, cancellationToken);
    }

    /// <inheritdoc />
    public async Task ReportPhaseCompleteAsync(
        int phaseNumber,
        string phaseName,
        int totalPhases,
        bool success,
        CancellationToken cancellationToken = default)
    {
        var progress = phaseNumber + 0.9; // Almost complete, waiting for next phase
        var total = totalPhases;
        var status = success ? "Complete" : "Failed";
        var message = $"Phase {phaseNumber}/{totalPhases}: {phaseName} - {status}";

        await ReportProgressAsync(progress, total, message, cancellationToken);
    }
}
