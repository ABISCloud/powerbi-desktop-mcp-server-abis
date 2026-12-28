using System;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Infrastructure.Logging;

/// <summary>
/// Adapter to bridge FileLogger to Microsoft.Extensions.Logging.ILogger&lt;T&gt;
/// </summary>
public class FileLoggerExtensionsLogger<T> : ILogger<T>
{
    private readonly FileLogger? _fileLogger;

    public FileLoggerExtensionsLogger(FileLogger? fileLogger)
    {
        _fileLogger = fileLogger;
    }

    /// <summary>
    /// Gets the underlying FileLogger instance
    /// </summary>
    public FileLogger? GetFileLogger() => _fileLogger;

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => _fileLogger != null;

    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (_fileLogger == null || !IsEnabled(logLevel))
            return;

        var message = formatter(state, exception);
        
        // Map Microsoft.Extensions.Logging.LogLevel to FileLogger methods
        switch (logLevel)
        {
            case LogLevel.Trace:
            case LogLevel.Debug:
                _fileLogger.LogDebugAsync(message).GetAwaiter().GetResult();
                break;
            case LogLevel.Information:
                _fileLogger.LogInfoAsync(message).GetAwaiter().GetResult();
                break;
            case LogLevel.Warning:
                _fileLogger.LogWarningAsync(message).GetAwaiter().GetResult();
                break;
            case LogLevel.Error:
            case LogLevel.Critical:
                _fileLogger.LogErrorAsync(message, exception).GetAwaiter().GetResult();
                break;
            case LogLevel.None:
                // Do nothing
                break;
        }
    }
}
