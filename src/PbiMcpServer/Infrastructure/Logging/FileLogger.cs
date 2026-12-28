using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Infrastructure.Logging;

/// <summary>
/// Simple file-based logger for MCP server operations
/// Maintains two log files:
/// 1. Full log with timestamp (all log levels)
/// 2. Errors and warnings only log (standard filename for easy access)
/// </summary>
public class FileLogger
{
    private readonly string _logFilePath;
    private readonly string _errorsWarningsLogFilePath;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly bool _enabled;

    public FileLogger(string? logDirectory = null, bool enabled = true)
    {
        _enabled = enabled;
        
        if (!enabled)
        {
            _logFilePath = string.Empty;
            _errorsWarningsLogFilePath = string.Empty;
            return;
        }

        // Default to %LOCALAPPDATA%\PbiMcpServer\Logs\
        if (string.IsNullOrEmpty(logDirectory))
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            logDirectory = Path.Combine(localAppData, "PbiMcpServer", "Logs");
        }

        // Ensure log directory exists
        try
        {
            Directory.CreateDirectory(logDirectory);
        }
        catch (Exception ex)
        {
            // If we can't create the log directory, write to stderr
            Console.Error.WriteLine($"WARNING: Could not create log directory {logDirectory}: {ex.Message}");
            Console.Error.WriteLine($"Logging will be disabled.");
            _enabled = false;
            _logFilePath = string.Empty;
            _errorsWarningsLogFilePath = string.Empty;
            return;
        }

        // Create full log file with timestamp: PbiMcpServer-YYYYMMDD-HHmmss.log
        var timestamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        var fileName = $"PbiMcpServer-{timestamp}.log";
        _logFilePath = Path.Combine(logDirectory, fileName);
        
        // Create errors and warnings log file with standard name: MCP-Errors-Warnings.log
        _errorsWarningsLogFilePath = Path.Combine(logDirectory, "MCP-Errors-Warnings.log");
        
        // Write initial message to both log files immediately to verify they're writable
        try
        {
            var initialMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INFO] Log file created: {_logFilePath}\n";
            File.AppendAllText(_logFilePath, initialMessage, Encoding.UTF8);
            
            var errorsWarningsInitialMessage = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] [INFO] Errors and warnings log file created: {_errorsWarningsLogFilePath}\n";
            File.AppendAllText(_errorsWarningsLogFilePath, errorsWarningsInitialMessage, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"WARNING: Could not write to log file {_logFilePath}: {ex.Message}");
            Console.Error.WriteLine($"Logging will be disabled.");
            _enabled = false;
            _logFilePath = string.Empty;
            _errorsWarningsLogFilePath = string.Empty;
        }
    }

    /// <summary>
    /// Path to the full log file (with timestamp)
    /// </summary>
    public string LogFilePath => _logFilePath;

    /// <summary>
    /// Path to the errors and warnings only log file (standard filename)
    /// Standard location: %LOCALAPPDATA%\PbiMcpServer\Logs\MCP-Errors-Warnings.log
    /// </summary>
    public string ErrorsWarningsLogFilePath => _errorsWarningsLogFilePath;

    /// <summary>
    /// Logs an informational message
    /// </summary>
    public async Task LogInfoAsync(string message, CancellationToken cancellationToken = default)
    {
        await LogAsync("INFO", message, cancellationToken);
    }

    /// <summary>
    /// Logs a warning message
    /// </summary>
    public async Task LogWarningAsync(string message, CancellationToken cancellationToken = default)
    {
        await LogAsync("WARN", message, cancellationToken);
    }

    /// <summary>
    /// Logs a warning message synchronously (for use in synchronous contexts)
    /// </summary>
    public void LogWarning(string format, params object[] args)
    {
        if (!_enabled || string.IsNullOrEmpty(_logFilePath))
            return;

        var message = args != null && args.Length > 0 ? string.Format(format, args) : format;
        // Use GetAwaiter().GetResult() to call async method synchronously
        LogWarningAsync(message).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Logs an error message
    /// </summary>
    public async Task LogErrorAsync(string message, Exception? exception = null, CancellationToken cancellationToken = default)
    {
        var fullMessage = exception != null 
            ? $"{message}\nException: {exception}\nStackTrace: {exception.StackTrace}" 
            : message;
        await LogAsync("ERROR", fullMessage, cancellationToken);
    }

    /// <summary>
    /// Logs a debug message
    /// </summary>
    public async Task LogDebugAsync(string message, CancellationToken cancellationToken = default)
    {
        await LogAsync("DEBUG", message, cancellationToken);
    }

    /// <summary>
    /// Logs an MCP request
    /// </summary>
    public async Task LogRequestAsync(string method, object? parameters, CancellationToken cancellationToken = default)
    {
        var paramsStr = parameters != null 
            ? System.Text.Json.JsonSerializer.Serialize(parameters) 
            : "null";
        await LogAsync("REQUEST", $"{method} | Params: {paramsStr}", cancellationToken);
    }

    /// <summary>
    /// Logs an MCP response
    /// </summary>
    public async Task LogResponseAsync(string method, object? result, bool isError = false, object? error = null, CancellationToken cancellationToken = default)
    {
        var resultStr = result != null 
            ? System.Text.Json.JsonSerializer.Serialize(result) 
            : "null";
        
        var level = isError ? "ERROR" : "RESPONSE";
        var message = $"{method} | Result: {resultStr}";
        
        // Include error details when logging errors
        if (isError && error != null)
        {
            var errorStr = System.Text.Json.JsonSerializer.Serialize(error);
            message += $" | Error: {errorStr}";
        }
        
        await LogAsync(level, message, cancellationToken);
    }

    private async Task LogAsync(string level, string message, CancellationToken cancellationToken)
    {
        if (!_enabled || string.IsNullOrEmpty(_logFilePath))
            return;

        try
        {
            await _lock.WaitAsync(cancellationToken);
            try
            {
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff");
                var logEntry = $"[{timestamp}] [{level}] {message}\n";
                
                // Always write to the full log file
                await File.AppendAllTextAsync(_logFilePath, logEntry, Encoding.UTF8, cancellationToken);
                
                // Also write errors and warnings to the dedicated errors/warnings log file
                if (level == "ERROR" || level == "WARN")
                {
                    if (!string.IsNullOrEmpty(_errorsWarningsLogFilePath))
                    {
                        await File.AppendAllTextAsync(_errorsWarningsLogFilePath, logEntry, Encoding.UTF8, cancellationToken);
                    }
                }
            }
            finally
            {
                _lock.Release();
            }
        }
        catch
        {
            // Silently fail if logging fails (don't break the MCP server)
        }
    }
}

