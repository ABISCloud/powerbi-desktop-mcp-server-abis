using System.Threading;
using System.Threading.Tasks;

namespace PbiMcpServer.Contracts;

/// <summary>
/// Interface for reporting progress during long-running MCP operations.
/// Implements MCP specification: notifications/progress with progressToken.
/// </summary>
public interface IProgressReporter
{
    /// <summary>
    /// Gets whether progress reporting is enabled (progressToken was provided).
    /// </summary>
    bool IsEnabled { get; }

    /// <summary>
    /// Reports progress to the MCP client.
    /// </summary>
    /// <param name="progress">Current progress value (must increase with each call)</param>
    /// <param name="total">Optional total value for percentage calculation</param>
    /// <param name="message">Optional human-readable progress message</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task ReportProgressAsync(
        double progress, 
        double? total = null, 
        string? message = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reports a phase starting.
    /// </summary>
    /// <param name="phaseNumber">Phase number (0-based)</param>
    /// <param name="phaseName">Phase name</param>
    /// <param name="totalPhases">Total number of phases</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task ReportPhaseStartAsync(
        int phaseNumber,
        string phaseName,
        int totalPhases,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Reports a phase completed.
    /// </summary>
    /// <param name="phaseNumber">Phase number (0-based)</param>
    /// <param name="phaseName">Phase name</param>
    /// <param name="totalPhases">Total number of phases</param>
    /// <param name="success">Whether the phase succeeded</param>
    /// <param name="cancellationToken">Cancellation token</param>
    Task ReportPhaseCompleteAsync(
        int phaseNumber,
        string phaseName,
        int totalPhases,
        bool success,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Null object implementation for when progress reporting is disabled.
/// </summary>
public class NullProgressReporter : IProgressReporter
{
    public static readonly NullProgressReporter Instance = new();
    
    public bool IsEnabled => false;

    public Task ReportProgressAsync(double progress, double? total = null, string? message = null, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task ReportPhaseStartAsync(int phaseNumber, string phaseName, int totalPhases, CancellationToken cancellationToken = default)
        => Task.CompletedTask;

    public Task ReportPhaseCompleteAsync(int phaseNumber, string phaseName, int totalPhases, bool success, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
