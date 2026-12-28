using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using PbiMcpServer.Contracts;
using PbiMcpServer.Capabilities.Prerequisites;

namespace PbiMcpServer.Capabilities;

/// <summary>
/// Optional interface for capabilities that support progress reporting.
/// MCP clients can request progress updates by including _meta.progressToken in the request.
/// </summary>
public interface IProgressAwareCapability : IMcpCapability
{
    /// <summary>
    /// Sets the progress reporter for this capability.
    /// Called by McpServerHost before HandleAsync if progressToken was provided.
    /// </summary>
    /// <param name="reporter">Progress reporter instance, or null if progress not requested</param>
    void SetProgressReporter(IProgressReporter? reporter);
}

/// <summary>
/// Base interface for MCP capabilities
/// </summary>
public interface IMcpCapability
{
    /// <summary>
    /// Gets the capability name (e.g., "model.info", "model.explorer/inspect")
    /// </summary>
    string Name { get; }

    /// <summary>
    /// Handles the capability request
    /// </summary>
    Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default);
}

/// <summary>
/// Marks a capability that never touches the connected Power BI model: it works on files or on the
/// ABIS bridge only. The host runs it without a model connection and without taking the TOM lock.
///
/// Every capability without this marker is treated as model-bound: the host serializes it behind
/// the TOM lock (TOM is not thread-safe) and makes sure a model is connected first. Add the marker
/// only when the capability cannot reach TOM or ADOMD through any of its dependencies.
/// </summary>
public interface IModelIndependentCapability : IMcpCapability
{
}

/// <summary>
/// Optional interface for capabilities that require prerequisite setup before execution.
///
/// IDEMPOTENCY CONTRACT:
/// - EnsurePrerequisitesAsync MUST be safe to call multiple times
/// - Subsequent calls should return cached/fast results if prerequisites already satisfied
/// - Side effects (e.g., connection establishment) should be guarded with state checks
/// - Implementations should track execution state to avoid redundant work
/// </summary>
public interface ICapabilityWithPrerequisites : IMcpCapability
{
    /// <summary>
    /// Ensures all prerequisites are met before capability execution.
    /// This method is IDEMPOTENT - safe to call multiple times.
    ///
    /// Prerequisites are executed in dependency order. If a step fails,
    /// dependent steps are skipped and the result indicates the failure chain.
    /// </summary>
    /// <param name="parameters">Tool parameters (may influence prerequisite behavior)</param>
    /// <param name="logger">Optional logger for audit trail compliance</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Result with success/failure, severity, steps executed, and retry guidance</returns>
    Task<PrerequisiteResult> EnsurePrerequisitesAsync(
        JsonElement? parameters,
        IPrerequisiteLogger? logger = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the ordered list of prerequisite steps this capability requires.
    /// Used for documentation and dependency analysis.
    /// </summary>
    IReadOnlyList<PrerequisiteStepDefinition> GetPrerequisiteSteps();
}

/// <summary>
/// Static definition of a prerequisite step (for discovery/documentation).
/// </summary>
public record PrerequisiteStepDefinition(
    string StepId,
    string Description,
    string? DependsOn = null,
    bool IsRequired = true);

