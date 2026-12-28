using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Infrastructure.Robustness;

/// <summary>
/// SaveChanges Policy - Wraps SaveChanges with retry logic and error classification
/// 1-2 retries for transient errors only, no retry for DAX/schema errors
/// </summary>
public class SaveChangesPolicy
{
    private readonly FileLogger? _logger;
    private const int MaxRetries = 2;

    public SaveChangesPolicy(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Executes SaveChanges with retry policy
    /// Retries only for transient errors (ENGINE_BUSY)
    /// </summary>
    public async Task<SaveChangesResult> ExecuteWithRetryAsync(
        Model model,
        CancellationToken cancellationToken = default)
    {
        // Check cancellation at start
        cancellationToken.ThrowIfCancellationRequested();

        int attempt = 0;
        Exception? lastException = null;

        while (attempt <= MaxRetries)
        {
            try
            {
                // Check cancellation before each attempt
                cancellationToken.ThrowIfCancellationRequested();

                if (_logger != null && attempt > 0)
                {
                    await _logger.LogInfoAsync(
                        $"SaveChangesPolicy: Retry attempt {attempt} of {MaxRetries}",
                        cancellationToken);
                }

                model.SaveChanges();

                if (_logger != null)
                {
                    await _logger.LogInfoAsync(
                        $"SaveChangesPolicy: SaveChanges succeeded (attempt {attempt + 1})",
                        cancellationToken);
                }

                return new SaveChangesResult
                {
                    Success = true,
                    Attempts = attempt + 1
                };
            }
            catch (OperationCanceledException)
            {
                // Re-throw cancellation exceptions immediately
                throw;
            }
            catch (Exception ex)
            {
                lastException = ex;
                var classified = ErrorClassifier.Classify(ex);

                if (_logger != null)
                {
                    await _logger.LogErrorAsync(
                        $"SaveChangesPolicy: SaveChanges failed (attempt {attempt + 1}): {classified.Message} " +
                        $"(Classification: {classified.Classification}, Retryable: {classified.Retryable})",
                        ex,
                        cancellationToken);
                }

                // Don't retry if error is not retryable
                if (!classified.Retryable)
                {
                    return new SaveChangesResult
                    {
                        Success = false,
                        Attempts = attempt + 1,
                        Error = classified,
                        Exception = ex
                    };
                }

                // Don't retry if we've exhausted retries
                if (attempt >= MaxRetries)
                {
                    return new SaveChangesResult
                    {
                        Success = false,
                        Attempts = attempt + 1,
                        Error = classified,
                        Exception = ex
                    };
                }

                // Wait before retry (exponential backoff)
                var delayMs = 100 * (int)Math.Pow(2, attempt);
                if (_logger != null)
                {
                    await _logger.LogDebugAsync(
                        $"SaveChangesPolicy: Waiting {delayMs}ms before retry...",
                        cancellationToken);
                }

                await Task.Delay(delayMs, cancellationToken);
                attempt++;
            }
        }

        // Should never reach here, but handle it
        return new SaveChangesResult
        {
            Success = false,
            Attempts = attempt,
            Error = lastException != null ? ErrorClassifier.Classify(lastException) : null,
            Exception = lastException
        };
    }
}

/// <summary>
/// Result of SaveChanges operation with retry policy
/// </summary>
public class SaveChangesResult
{
    public bool Success { get; set; }
    public int Attempts { get; set; }
    public ClassifiedError? Error { get; set; }
    public Exception? Exception { get; set; }
}

