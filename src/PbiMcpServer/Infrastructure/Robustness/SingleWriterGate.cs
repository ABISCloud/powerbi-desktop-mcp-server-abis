using System.Collections.Concurrent;
using System.Threading;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Infrastructure.Robustness;

/// <summary>
/// Single-Writer Gate - Ensures only one write operation executes at a time per (port+database)
/// Uses SemaphoreSlim per port+database combination to prevent parallel write conflicts.
/// Desktop + engine are not safe for parallel writes.
/// </summary>
public class SingleWriterGate
{
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new();
    private readonly FileLogger? _logger;

    public SingleWriterGate(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Gets a semaphore for the given port+database combination
    /// Creates one if it doesn't exist
    /// </summary>
    private SemaphoreSlim GetGate(string port, string databaseName)
    {
        var key = $"{port}|{databaseName}";
        return _gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
    }

    /// <summary>
    /// Executes an operation with single-writer gate protection
    /// Ensures only one write executes at a time for the given port+database
    /// </summary>
    public async Task<T> ExecuteWithGateAsync<T>(
        string port,
        string databaseName,
        Func<Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        var gate = GetGate(port, databaseName);
        
        if (_logger != null)
        {
            await _logger.LogDebugAsync(
                $"SingleWriterGate: Waiting for write gate (Port={port}, Database={databaseName})...",
                cancellationToken);
        }

        await gate.WaitAsync(cancellationToken);

        try
        {
            if (_logger != null)
            {
                await _logger.LogDebugAsync(
                    $"SingleWriterGate: Acquired write gate (Port={port}, Database={databaseName})",
                    cancellationToken);
            }

            return await operation();
        }
        finally
        {
            gate.Release();

            if (_logger != null)
            {
                await _logger.LogDebugAsync(
                    $"SingleWriterGate: Released write gate (Port={port}, Database={databaseName})",
                    cancellationToken);
            }
        }
    }

    /// <summary>
    /// Executes an operation with single-writer gate protection (void return)
    /// </summary>
    public async Task ExecuteWithGateAsync(
        string port,
        string databaseName,
        Func<Task> operation,
        CancellationToken cancellationToken = default)
    {
        await ExecuteWithGateAsync(port, databaseName, async () =>
        {
            await operation();
            return true;
        }, cancellationToken);
    }

    /// <summary>
    /// Cleans up gates for disconnected sessions
    /// </summary>
    public void CleanupGate(string port, string databaseName)
    {
        var key = $"{port}|{databaseName}";
        if (_gates.TryRemove(key, out var gate))
        {
            try
            {
                gate.Dispose();
            }
            catch
            {
                // Ignore disposal errors
            }

            if (_logger != null)
            {
                _ = _logger.LogDebugAsync($"SingleWriterGate: Cleaned up gate for {key}");
            }
        }
    }

    /// <summary>
    /// Cleans up all gates (for shutdown)
    /// </summary>
    public void Dispose()
    {
        foreach (var gate in _gates.Values)
        {
            try
            {
                gate.Dispose();
            }
            catch
            {
                // Ignore disposal errors
            }
        }
        _gates.Clear();
    }
}

