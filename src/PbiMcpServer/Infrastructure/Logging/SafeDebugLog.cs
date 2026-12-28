using System;
using System.IO;
using System.Text.Json;

namespace PbiMcpServer.Infrastructure.Logging;

/// <summary>
/// Safe debug logging that never throws exceptions and only writes when explicitly enabled.
/// Debug logging is DISABLED by default.
/// Set environment variable PBI_MCP_DEBUG_LOGS=true to enable.
/// </summary>
public static class SafeDebugLog
{
    private static readonly bool _enabled;
    private static readonly string _logPath;
    private static readonly object _lock = new();

    static SafeDebugLog()
    {
        var enableDebugLogs = Environment.GetEnvironmentVariable("PBI_MCP_DEBUG_LOGS");
        _enabled = enableDebugLogs?.Equals("true", StringComparison.OrdinalIgnoreCase) == true;
        
        // Use temp directory - works on any machine
        _logPath = Path.Combine(Path.GetTempPath(), "PbiMcpServer", ".cursor", "debug.log");
        
        if (_enabled)
        {
            try
            {
                var dir = Path.GetDirectoryName(_logPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
            catch
            {
                // Silently disable if we can't create the directory
                _enabled = false;
            }
        }
    }

    /// <summary>
    /// Write a debug log entry. Safe to call - never throws exceptions.
    /// </summary>
    public static void Write(object logEntry)
    {
        if (!_enabled) return;
        
        try
        {
            var json = JsonSerializer.Serialize(logEntry);
            lock (_lock)
            {
                File.AppendAllText(_logPath, json + "\n");
            }
        }
        catch
        {
            // Silently ignore all errors
        }
    }
    
    /// <summary>
    /// Write a raw string to the debug log. Safe to call - never throws exceptions.
    /// </summary>
    public static void WriteRaw(string message)
    {
        if (!_enabled) return;
        
        try
        {
            lock (_lock)
            {
                File.AppendAllText(_logPath, message + "\n");
            }
        }
        catch
        {
            // Silently ignore all errors
        }
    }
}









