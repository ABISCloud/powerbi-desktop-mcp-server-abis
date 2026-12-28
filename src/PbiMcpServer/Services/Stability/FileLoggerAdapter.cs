using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Stability;

/// <summary>
/// Adapter to bridge FileLogger to IFileLogger interface
/// </summary>
public class FileLoggerAdapter : IFileLogger
{
    private readonly FileLogger? _logger;

    public FileLoggerAdapter(FileLogger? logger)
    {
        _logger = logger;
    }

    public Task LogDebugAsync(string message, CancellationToken token)
    {
        if (_logger != null)
        {
            return _logger.LogInfoAsync(message, token); // FileLogger doesn't have LogDebug, use LogInfo
        }
        return Task.CompletedTask;
    }

    public Task LogInfoAsync(string message, CancellationToken token)
    {
        if (_logger != null)
        {
            return _logger.LogInfoAsync(message, token);
        }
        return Task.CompletedTask;
    }

    public Task LogWarningAsync(string message, CancellationToken token)
    {
        if (_logger != null)
        {
            return _logger.LogWarningAsync(message, token);
        }
        return Task.CompletedTask;
    }
}

