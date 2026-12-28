using System;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Connection;

/// <summary>
/// Write Lease Service - Single global lock for write operations
/// Prevents concurrent writes that corrupt Desktop
/// </summary>
public class WriteLeaseService : IDisposable
{
    private readonly SemaphoreSlim _writeSemaphore = new SemaphoreSlim(1, 1);
    private readonly FileLogger? _logger;
    private string? _currentWriteOperation = null;
    private DateTime? _leaseAcquiredAt = null;
    private const int MaxHoldWarningThresholdSeconds = 30;

    public WriteLeaseService(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Acquires write lease for an operation
    /// Returns false if lease is already held (reject for safety)
    /// </summary>
    public async Task<bool> TryAcquireLeaseAsync(
        string operationName,
        CancellationToken cancellationToken = default)
    {
        // Try to acquire semaphore (non-blocking check first)
        if (!await _writeSemaphore.WaitAsync(0, cancellationToken))
        {
            // Lease already held - reject for safety
            if (_logger != null)
            {
                await _logger.LogWarningAsync(
                    $"Write lease rejected for '{operationName}': " +
                    $"Another write operation is in progress: '{_currentWriteOperation}' " +
                    $"(acquired at {_leaseAcquiredAt}). " +
                    $"Desktop does not support concurrent writes.",
                    cancellationToken);
            }
            return false;
        }

        // Lease acquired
        _currentWriteOperation = operationName;
        _leaseAcquiredAt = DateTime.UtcNow;
        
        if (_logger != null)
        {
            await _logger.LogInfoAsync(
                $"Write lease acquired for '{operationName}'",
                cancellationToken);
        }
        
        return true;
    }

    /// <summary>
    /// Releases write lease
    /// </summary>
    public void ReleaseLease(string operationName)
    {
        if (_currentWriteOperation != operationName)
        {
            if (_logger != null)
            {
                _logger.LogWarningAsync(
                    $"Write lease release mismatch: Expected '{_currentWriteOperation}', got '{operationName}'",
                    cancellationToken: default).Wait();
            }
        }

        _currentWriteOperation = null;
        _leaseAcquiredAt = null;
        _writeSemaphore.Release();
        
        if (_logger != null)
        {
            _logger.LogInfoAsync(
                $"Write lease released for '{operationName}'",
                cancellationToken: default).Wait();
        }
    }

    /// <summary>
    /// Executes write operation with lease protection
    /// </summary>
    public async Task<T> ExecuteWithLeaseAsync<T>(
        string operationName,
        Func<CancellationToken, Task<T>> operation,
        CancellationToken cancellationToken = default)
    {
        if (!await TryAcquireLeaseAsync(operationName, cancellationToken))
        {
            throw new InvalidOperationException(
                $"Write operation '{operationName}' rejected: " +
                $"Another write operation is in progress. " +
                $"Desktop does not support concurrent writes. " +
                $"Wait for current operation to complete or restart Desktop.");
        }

        var leaseStartTime = DateTime.UtcNow;
        var maxHoldWarningThreshold = TimeSpan.FromSeconds(MaxHoldWarningThresholdSeconds);

        try
        {
            var result = await operation(cancellationToken);
            
            // Sanity check: Warn if lease held too long (indicates hung operation)
            var holdDuration = DateTime.UtcNow - leaseStartTime;
            if (holdDuration > maxHoldWarningThreshold && _logger != null)
            {
                await _logger.LogWarningAsync(
                    $"Write lease held for '{operationName}' exceeded {maxHoldWarningThreshold.TotalSeconds}s " +
                    $"(actual: {holdDuration.TotalSeconds:F1}s). " +
                    $"This may indicate a hung operation. " +
                    $"Lease will NOT be force-released (unsafe). " +
                    $"If operation is stuck, restart Desktop.",
                    cancellationToken);
            }
            
            return result;
        }
        finally
        {
            ReleaseLease(operationName);
        }
    }

    /// <summary>
    /// Executes write operation with lease protection (void return)
    /// </summary>
    public async Task ExecuteWithLeaseAsync(
        string operationName,
        Func<CancellationToken, Task> operation,
        CancellationToken cancellationToken = default)
    {
        await ExecuteWithLeaseAsync<object?>(operationName, async (ct) =>
        {
            await operation(ct);
            return null;
        }, cancellationToken);
    }

    public void Dispose()
    {
        _writeSemaphore?.Dispose();
    }
}

