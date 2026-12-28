using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Services.Stability;

/// <summary>
/// Interface for logging in the Idle Model Fence system
/// </summary>
public interface IFileLogger
{
    Task LogDebugAsync(string message, CancellationToken token);
    Task LogInfoAsync(string message, CancellationToken token);
    Task LogWarningAsync(string message, CancellationToken token);
}

