using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Services.Stability;

/// <summary>
/// Null logger implementation for when no logger is provided
/// </summary>
public class NullLogger : IFileLogger
{
    public Task LogDebugAsync(string message, CancellationToken token) => Task.CompletedTask;
    public Task LogInfoAsync(string message, CancellationToken token) => Task.CompletedTask;
    public Task LogWarningAsync(string message, CancellationToken token) => Task.CompletedTask;
}

