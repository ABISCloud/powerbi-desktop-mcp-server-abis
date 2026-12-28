using System;
using System.Collections.Generic;

namespace PbiMcpServer.Capabilities.Prerequisites;

/// <summary>
/// Severity level for prerequisite results, enabling graduated responses.
/// </summary>
public enum PrerequisiteSeverity
{
    Info,       // Informational only, execution proceeds
    Warning,    // Non-blocking issue, execution proceeds with degraded mode possible
    Error,      // Blocking issue, execution halted
    Critical    // System-level failure, capability unavailable
}

/// <summary>
/// Describes retry behavior for transient vs permanent failures.
/// </summary>
public enum RetryGuidance
{
    NoRetry,            // Permanent failure, do not retry
    RetryImmediate,     // Transient, retry immediately
    RetryWithBackoff,   // Transient, retry with exponential backoff
    RetryAfterAction    // Requires user action before retry (e.g., start Power BI)
}

/// <summary>
/// Individual prerequisite step with execution state and dependency tracking.
/// </summary>
public record PrerequisiteStep(
    string StepId,
    string Description,
    PrerequisiteSeverity Severity,
    bool Executed,
    bool Success,
    string? ErrorMessage = null,
    string? DependsOn = null,      // StepId of dependency (null = no dependency)
    TimeSpan? Duration = null,
    IReadOnlyList<string>? TroubleshootingCommands = null);

/// <summary>
/// Rich prerequisite result with severity, dependency chain, retry guidance, and audit data.
/// </summary>
public record PrerequisiteResult
{
    public bool Success { get; init; }
    public PrerequisiteSeverity Severity { get; init; } = PrerequisiteSeverity.Info;
    public RetryGuidance RetryGuidance { get; init; } = RetryGuidance.NoRetry;
    public string? ErrorMessage { get; init; }
    public object? ErrorData { get; init; }

    /// <summary>
    /// Troubleshooting commands suggested for user to fix prerequisites.
    /// </summary>
    public IReadOnlyList<string> TroubleshootingCommands { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Ordered list of prerequisite steps executed (for audit trail and debugging).
    /// </summary>
    public IReadOnlyList<PrerequisiteStep> Steps { get; init; } = Array.Empty<PrerequisiteStep>();

    /// <summary>
    /// The step that caused failure (null if all succeeded).
    /// </summary>
    public PrerequisiteStep? FailedStep { get; init; }

    /// <summary>
    /// Total duration of all prerequisite checks.
    /// </summary>
    public TimeSpan TotalDuration { get; init; }

    /// <summary>
    /// Correlation ID for audit trail linkage.
    /// </summary>
    public string? CorrelationId { get; init; }

    public static PrerequisiteResult Ok(IReadOnlyList<PrerequisiteStep>? steps = null, TimeSpan? duration = null)
        => new()
        {
            Success = true,
            Steps = steps ?? Array.Empty<PrerequisiteStep>(),
            TotalDuration = duration ?? TimeSpan.Zero
        };

    public static PrerequisiteResult Fail(
        string message,
        PrerequisiteSeverity severity = PrerequisiteSeverity.Error,
        RetryGuidance retry = RetryGuidance.NoRetry,
        PrerequisiteStep? failedStep = null,
        IReadOnlyList<PrerequisiteStep>? steps = null,
        IReadOnlyList<string>? troubleshootingCommands = null)
        => new()
        {
            Success = false,
            ErrorMessage = message,
            Severity = severity,
            RetryGuidance = retry,
            FailedStep = failedStep,
            Steps = steps ?? Array.Empty<PrerequisiteStep>(),
            TroubleshootingCommands = troubleshootingCommands ?? failedStep?.TroubleshootingCommands ?? Array.Empty<string>()
        };
}
