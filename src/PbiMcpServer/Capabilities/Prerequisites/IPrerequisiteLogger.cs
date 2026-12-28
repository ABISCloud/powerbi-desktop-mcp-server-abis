using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Capabilities.Prerequisites;

/// <summary>
/// Logging contract for prerequisite execution, ensuring consistent audit trails.
/// </summary>
public interface IPrerequisiteLogger
{
    /// <summary>
    /// Logs the start of prerequisite execution for a capability.
    /// </summary>
    Task LogPrerequisiteStartAsync(
        string capabilityName,
        string correlationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Logs an individual prerequisite step execution.
    /// </summary>
    Task LogStepAsync(
        PrerequisiteStep step,
        string correlationId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Logs the completion of prerequisite execution with full result.
    /// </summary>
    Task LogPrerequisiteCompleteAsync(
        string capabilityName,
        PrerequisiteResult result,
        CancellationToken cancellationToken = default);
}
