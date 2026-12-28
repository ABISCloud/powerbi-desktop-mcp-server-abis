using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Rules;

namespace PbiMcpServer.Services.Connection;

/// <summary>
/// Model Health State Machine Service
/// Tracks model health with classifier-first approach - transition only on strong signatures
/// </summary>
public class ModelHealthStateService : IDisposable
{
    private ModelHealthState _currentState = ModelHealthState.Clean;
    private string? _frozenReason = null;
    private DateTime? _frozenTimestamp = null;
    private string? _poisonedReason = null;
    private DateTime? _poisonedTimestamp = null;
    private readonly FileLogger? _logger;
    private readonly PoisonSignatureClassifier _poisonClassifier;
    private readonly object _stateLock = new object();
    
    // Track last N write operation outcomes for pattern analysis
    private readonly Queue<HealthEvidenceRecord> _evidenceHistory = new Queue<HealthEvidenceRecord>();
    private const int MaxEvidenceHistory = 50;
    
    // Session fingerprint tracking for restart detection
    private string? _sessionFingerprint = null;

    public ModelHealthStateService(FileLogger? logger = null)
    {
        _logger = logger;
        _poisonClassifier = new PoisonSignatureClassifier();
    }

    public ModelHealthState CurrentState
    {
        get
        {
            lock (_stateLock)
            {
                return _currentState;
            }
        }
    }

    public bool IsFrozen => CurrentState == ModelHealthState.Frozen;
    public bool IsPoisoned => CurrentState == ModelHealthState.Poisoned;
    public bool IsDirty => CurrentState == ModelHealthState.Dirty;
    public bool IsClean => CurrentState == ModelHealthState.Clean;

    public string? FrozenReason => _frozenReason;
    public DateTime? FrozenTimestamp => _frozenTimestamp;
    public string? PoisonedReason => _poisonedReason;
    public DateTime? PoisonedTimestamp => _poisonedTimestamp;

    /// <summary>
    /// Records operation success - transitions DIRTY → CLEAN
    /// </summary>
    public Task RecordOperationSuccessAsync(
        string operation,
        CancellationToken cancellationToken = default)
    {
        lock (_stateLock)
        {
            if (_currentState == ModelHealthState.Dirty)
            {
                _currentState = ModelHealthState.Clean;
                _poisonedReason = null;
                _poisonedTimestamp = null;
                
                if (_logger != null)
                {
                    _ = _logger.LogInfoAsync(
                        $"Model health state transition: DIRTY → CLEAN (operation: {operation})",
                        cancellationToken);
                }
            }
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Records operation failure and classifies for state transition
    /// </summary>
    public Task RecordOperationFailureAsync(
        string operation,
        Exception exception,
        string? expression = null,
        CancellationToken cancellationToken = default)
    {
        RecordOperationFailureCore(operation, exception, expression, cancellationToken);
        return Task.CompletedTask;
    }

    private void RecordOperationFailureCore(
        string operation,
        Exception exception,
        string? expression,
        CancellationToken cancellationToken)
    {
        var stackTrace = exception.StackTrace ?? "";
        var isPoison = _poisonClassifier.IsPoisonSignature(exception, stackTrace);
        
        // Compute expression hash for evidence record
        var expressionHash = ComputeExpressionHash(expression);
        
        // Determine exception fingerprint
        var exceptionFingerprint = GetExceptionFingerprint(exception, stackTrace);
        
        lock (_stateLock)
        {
            var previousState = _currentState;
            ModelHealthState newState;
            string? reason = null;

            if (_currentState == ModelHealthState.Frozen)
            {
                // Already frozen - log additional error but don't change state
                if (_logger != null)
                {
                    _ = _logger.LogWarningAsync(
                        $"Model already in FROZEN state. Additional error: {exception.Message}",
                        cancellationToken);
                }
                return;
            }

            if (isPoison)
            {
                // Poison signature detected
                if (_currentState == ModelHealthState.Poisoned)
                {
                    // Multiple poison events - transition to FROZEN
                    newState = ModelHealthState.Frozen;
                    reason = $"Multiple poison events detected. Latest: {exceptionFingerprint}";
                    _frozenReason = reason;
                    _frozenTimestamp = DateTime.UtcNow;
                }
                else
                {
                    // Transition to POISONED
                    newState = ModelHealthState.Poisoned;
                    reason = $"Poison signature detected: {exceptionFingerprint}";
                    _poisonedReason = reason;
                    _poisonedTimestamp = DateTime.UtcNow;
                }
            }
            else
            {
                // Non-poison failure - transition to DIRTY (if not already POISONED/FROZEN)
                if (_currentState == ModelHealthState.Clean || _currentState == ModelHealthState.Dirty)
                {
                    newState = ModelHealthState.Dirty;
                    reason = $"Non-poison failure: {exception.GetType().Name}: {exception.Message}";
                }
                else
                {
                    // Already POISONED - stay POISONED (don't downgrade)
                    return;
                }
            }

            _currentState = newState;

            // Log Health Evidence Record
            var evidence = new HealthEvidenceRecord
            {
                Timestamp = DateTime.UtcNow,
                Operation = operation,
                ExpressionHash = expressionHash,
                RiskLevel = "Unknown", // Will be set by caller if available
                ExceptionFingerprint = exceptionFingerprint,
                PreviousState = previousState.ToString(),
                NewState = newState.ToString(),
                LeaseHeldDurationMs = null
            };
            
            AddEvidenceRecord(evidence);

            // Log outside lock (cannot await in lock)
            var stateTransition = $"{previousState} → {newState}";
            var logMessage = $"Model health state transition: {stateTransition}. " +
                           $"Operation: {operation}. " +
                           $"Reason: {reason}. " +
                           $"Exception: {exceptionFingerprint}";
            
            if (_logger != null)
            {
                if (newState == ModelHealthState.Frozen)
                {
                    _ = _logger.LogErrorAsync(logMessage, exception, cancellationToken);
                }
                else if (newState == ModelHealthState.Poisoned)
                {
                    _ = _logger.LogErrorAsync(logMessage, exception, cancellationToken);
                }
                else
                {
                    _ = _logger.LogWarningAsync(logMessage, cancellationToken);
                }
            }
        }
    }

    /// <summary>
    /// Checks if restart detected based on session fingerprint changes
    /// </summary>
    public bool CheckRestartDetected(
        string? currentPort,
        string? currentDatabaseId,
        DateTime? currentModelLastModified)
    {
        var newFingerprint = ComputeSessionFingerprint(currentPort, currentDatabaseId, currentModelLastModified);
        
        lock (_stateLock)
        {
            if (_sessionFingerprint != null && _sessionFingerprint != newFingerprint)
            {
                // Session fingerprint changed - restart detected
                if (_currentState == ModelHealthState.Frozen || 
                    _currentState == ModelHealthState.Poisoned ||
                    _currentState == ModelHealthState.Dirty)
                {
                    // Reset to CLEAN
                    _currentState = ModelHealthState.Clean;
                    _frozenReason = null;
                    _frozenTimestamp = null;
                    _poisonedReason = null;
                    _poisonedTimestamp = null;
                    
                    if (_logger != null)
                    {
                        _ = _logger.LogInfoAsync(
                            $"Restart detected (session fingerprint changed). Model health reset to CLEAN.",
                            cancellationToken: default);
                    }
                    
                    return true;
                }
            }
            
            _sessionFingerprint = newFingerprint;
            return false;
        }
    }

    /// <summary>
    /// Gets Health Evidence Records for debugging
    /// </summary>
    public List<HealthEvidenceRecord> GetEvidenceHistory()
    {
        lock (_stateLock)
        {
            return new List<HealthEvidenceRecord>(_evidenceHistory);
        }
    }

    private void AddEvidenceRecord(HealthEvidenceRecord record)
    {
        lock (_stateLock)
        {
            _evidenceHistory.Enqueue(record);
            if (_evidenceHistory.Count > MaxEvidenceHistory)
            {
                _evidenceHistory.Dequeue();
            }
        }
    }

    private string ComputeExpressionHash(string? expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return "none";
        
        using (var sha256 = SHA256.Create())
        {
            var hashBytes = sha256.ComputeHash(Encoding.UTF8.GetBytes(expression));
            return "sha256:" + Convert.ToBase64String(hashBytes).Substring(0, 16);
        }
    }

    private string GetExceptionFingerprint(Exception exception, string stackTrace)
    {
        var stackTraceUpper = stackTrace.ToUpperInvariant();
        
        if (stackTraceUpper.Contains("INFERTYPESFORCALCPARTITION"))
            return "InferTypesForCalcPartition";
        
        if (stackTraceUpper.Contains("LOCALE") && stackTraceUpper.Contains("4096") && stackTraceUpper.Contains("TMTRANSACTION.CPP"))
            return "Locale4096";
        
        if (stackTraceUpper.Contains("QUERYSTALENESSEVALUATOR"))
            return "QueryStalenessEvaluator";
        
        return exception.GetType().Name;
    }

    private string ComputeSessionFingerprint(string? port, string? databaseId, DateTime? lastModified)
    {
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(port)) parts.Add($"port:{port}");
        if (!string.IsNullOrEmpty(databaseId)) parts.Add($"db:{databaseId}");
        if (lastModified.HasValue) parts.Add($"modified:{lastModified.Value:yyyyMMddHHmmss}");
        
        return string.Join("|", parts);
    }

    public void Dispose()
    {
        // Cleanup if needed
    }
}

/// <summary>
/// Health Evidence Record - Stable schema for debugging patterns
/// </summary>
public class HealthEvidenceRecord
{
    public DateTime Timestamp { get; set; }
    public string Operation { get; set; } = "";
    public string ExpressionHash { get; set; } = "";
    public string RiskLevel { get; set; } = "";
    public string ExceptionFingerprint { get; set; } = "";
    public string PreviousState { get; set; } = "";
    public string NewState { get; set; } = "";
    public int? LeaseHeldDurationMs { get; set; }
}

