using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Utility;

/// <summary>
/// Service for monitoring MCP server logs in real-time
/// </summary>
public class LogMonitoringService
{
    private const string DefaultLogDirectory = @"%LOCALAPPDATA%\PbiMcpServer\Logs";
    private readonly FileLogger? _logger;
    private readonly string _logDirectory;

    public LogMonitoringService(FileLogger? logger = null, string? logDirectory = null)
    {
        _logger = logger;
        _logDirectory = logDirectory ?? Environment.ExpandEnvironmentVariables(DefaultLogDirectory);
    }

    /// <summary>
    /// Gets the most recent log file path
    /// </summary>
    public string? GetLatestLogFilePath()
    {
        if (!Directory.Exists(_logDirectory))
            return null;

        var logFiles = Directory.GetFiles(_logDirectory, "*.log", SearchOption.TopDirectoryOnly);
        if (logFiles.Length == 0)
            return null;

        return logFiles
            .OrderByDescending(f => File.GetLastWriteTime(f))
            .FirstOrDefault();
    }

    /// <summary>
    /// Gets all log files sorted by modification time (newest first)
    /// </summary>
    public List<LogFileInfo> GetAllLogFiles()
    {
        var logFiles = new List<LogFileInfo>();

        if (!Directory.Exists(_logDirectory))
            return logFiles;

        var files = Directory.GetFiles(_logDirectory, "*.log", SearchOption.TopDirectoryOnly);
        foreach (var file in files)
        {
            var fileInfo = new FileInfo(file);
            logFiles.Add(new LogFileInfo
            {
                Path = file,
                Name = fileInfo.Name,
                Size = fileInfo.Length,
                LastModified = fileInfo.LastWriteTime,
                Created = fileInfo.CreationTime
            });
        }

        return logFiles.OrderByDescending(f => f.LastModified).ToList();
    }

    /// <summary>
    /// Gets recent log entries from the latest log file
    /// </summary>
    public async Task<List<LogEntry>> GetRecentLogEntriesAsync(int count = 100, CancellationToken cancellationToken = default)
    {
        var logFilePath = GetLatestLogFilePath();
        if (string.IsNullOrEmpty(logFilePath) || !File.Exists(logFilePath))
            return new List<LogEntry>();

        try
        {
            var lines = await File.ReadAllLinesAsync(logFilePath, cancellationToken);
            var recentLines = lines.TakeLast(count).ToList();

            return recentLines
                .Select(ParseLogEntry)
                .Where(e => e != null)
                .Cast<LogEntry>()
                .ToList();
        }
        catch (Exception ex)
        {
            await (_logger?.LogErrorAsync($"Error reading log file: {ex.Message}", ex, cancellationToken) ?? Task.CompletedTask);
            return new List<LogEntry>();
        }
    }

    /// <summary>
    /// Monitors log file for new entries and invokes callback for each new entry
    /// </summary>
    public async Task MonitorLogsAsync(
        Func<LogEntry, Task> onNewEntry,
        CancellationToken cancellationToken = default,
        int pollIntervalSeconds = 2,
        string? filterLevel = null,
        string? filterPattern = null)
    {
        var lastPosition = 0;
        var logFilePath = GetLatestLogFilePath();

        if (string.IsNullOrEmpty(logFilePath))
        {
            await (_logger?.LogWarningAsync("No log file found for monitoring", cancellationToken) ?? Task.CompletedTask);
            return;
        }

        await (_logger?.LogInfoAsync($"Starting log monitoring: {logFilePath}", cancellationToken) ?? Task.CompletedTask);

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                if (!File.Exists(logFilePath))
                {
                    // Check for a new log file (server restarted)
                    var newLogFile = GetLatestLogFilePath();
                    if (newLogFile != null && newLogFile != logFilePath)
                    {
                        logFilePath = newLogFile;
                        lastPosition = 0;
                        await (_logger?.LogInfoAsync($"Switched to new log file: {logFilePath}", cancellationToken) ?? Task.CompletedTask);
                    }
                    else
                    {
                        await Task.Delay(TimeSpan.FromSeconds(pollIntervalSeconds), cancellationToken);
                        continue;
                    }
                }

                try
                {
                    var lines = await File.ReadAllLinesAsync(logFilePath, cancellationToken);
                    var currentPosition = lines.Length;

                    if (currentPosition > lastPosition)
                    {
                        var newLines = lines.Skip(lastPosition).ToList();
                        
                        foreach (var line in newLines)
                        {
                            var entry = ParseLogEntry(line);
                            if (entry == null)
                                continue;

                            // Apply filters
                            if (!string.IsNullOrEmpty(filterLevel) && 
                                !entry.Level.Equals(filterLevel, StringComparison.OrdinalIgnoreCase))
                                continue;

                            if (!string.IsNullOrEmpty(filterPattern) &&
                                !entry.Message.Contains(filterPattern, StringComparison.OrdinalIgnoreCase))
                                continue;

                            await onNewEntry(entry);
                        }

                        lastPosition = currentPosition;
                    }
                }
                catch (IOException)
                {
                    // File might be locked, wait and retry
                    await Task.Delay(TimeSpan.FromSeconds(pollIntervalSeconds), cancellationToken);
                    continue;
                }

                await Task.Delay(TimeSpan.FromSeconds(pollIntervalSeconds), cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
            await (_logger?.LogInfoAsync("Log monitoring cancelled", cancellationToken) ?? Task.CompletedTask);
        }
        catch (Exception ex)
        {
            await (_logger?.LogErrorAsync($"Error during log monitoring: {ex.Message}", ex, cancellationToken) ?? Task.CompletedTask);
        }
    }

    /// <summary>
    /// Gets log entries matching specific criteria
    /// </summary>
    public async Task<List<LogEntry>> GetLogEntriesAsync(
        string? level = null,
        string? pattern = null,
        DateTime? startTime = null,
        DateTime? endTime = null,
        int maxEntries = 1000,
        CancellationToken cancellationToken = default)
    {
        var logFilePath = GetLatestLogFilePath();
        if (string.IsNullOrEmpty(logFilePath) || !File.Exists(logFilePath))
            return new List<LogEntry>();

        try
        {
            var lines = await File.ReadAllLinesAsync(logFilePath, cancellationToken);
            var entries = lines
                .Select(ParseLogEntry)
                .Where(e => e != null)
                .Cast<LogEntry>()
                .ToList();

            // Apply filters
            if (!string.IsNullOrEmpty(level))
            {
                entries = entries.Where(e => e.Level.Equals(level, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (!string.IsNullOrEmpty(pattern))
            {
                entries = entries.Where(e => e.Message.Contains(pattern, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            if (startTime.HasValue)
            {
                entries = entries.Where(e => e.Timestamp >= startTime.Value).ToList();
            }

            if (endTime.HasValue)
            {
                entries = entries.Where(e => e.Timestamp <= endTime.Value).ToList();
            }

            return entries.TakeLast(maxEntries).ToList();
        }
        catch (Exception ex)
        {
            await (_logger?.LogErrorAsync($"Error reading log entries: {ex.Message}", ex, cancellationToken) ?? Task.CompletedTask);
            return new List<LogEntry>();
        }
    }

    /// <summary>
    /// Parses a log line into a LogEntry object
    /// </summary>
    private LogEntry? ParseLogEntry(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return null;

        // Expected format: [YYYY-MM-DD HH:mm:ss.fff] [LEVEL] Message
        var timestampMatch = System.Text.RegularExpressions.Regex.Match(line, @"\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3})\]");
        if (!timestampMatch.Success)
            return null;

        if (!DateTime.TryParse(timestampMatch.Groups[1].Value, out var timestamp))
            return null;

        var levelMatch = System.Text.RegularExpressions.Regex.Match(line, @"\[(\w+)\]");
        var level = levelMatch.Success ? levelMatch.Groups[1].Value : "UNKNOWN";

        // Extract message (everything after the level)
        var messageStart = line.IndexOf($"[{level}]", StringComparison.Ordinal);
        var message = messageStart >= 0 && messageStart + level.Length + 2 < line.Length
            ? line.Substring(messageStart + level.Length + 3).Trim()
            : line.Trim();

        return new LogEntry
        {
            Timestamp = timestamp,
            Level = level,
            Message = message,
            RawLine = line
        };
    }
}

/// <summary>
/// Information about a log file
/// </summary>
public class LogFileInfo
{
    public string Path { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public long Size { get; set; }
    public DateTime LastModified { get; set; }
    public DateTime Created { get; set; }
}

/// <summary>
/// A parsed log entry
/// </summary>
public class LogEntry
{
    public DateTime Timestamp { get; set; }
    public string Level { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public string RawLine { get; set; } = string.Empty;
}























