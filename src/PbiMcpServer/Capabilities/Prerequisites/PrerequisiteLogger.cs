using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Capabilities.Prerequisites;

/// <summary>
/// Prerequisite logger that bridges prerequisite execution events to the existing FileLogger for audit trails.
/// </summary>
public class PrerequisiteLogger : IPrerequisiteLogger
{
    private readonly FileLogger? _fileLogger;

    public PrerequisiteLogger(FileLogger? fileLogger = null)
    {
        _fileLogger = fileLogger;
    }

    public async Task LogPrerequisiteStartAsync(string capabilityName, string correlationId, CancellationToken cancellationToken = default)
    {
        if (_fileLogger != null)
        {
            await _fileLogger.LogInfoAsync(
                $"[PREREQ:{correlationId}] Starting prerequisites for {capabilityName}",
                cancellationToken);
        }
    }

    public async Task LogStepAsync(PrerequisiteStep step, string correlationId, CancellationToken cancellationToken = default)
    {
        if (_fileLogger != null)
        {
            var status = step.Success ? "OK" : "FAILED";
            var duration = step.Duration?.TotalMilliseconds.ToString("F0", CultureInfo.InvariantCulture) ?? "?";
            await _fileLogger.LogInfoAsync(
                $"[PREREQ:{correlationId}] Step '{step.StepId}' {status} ({duration}ms) - {step.Description}",
                cancellationToken);
        }
    }

    public async Task LogPrerequisiteCompleteAsync(string capabilityName, PrerequisiteResult result, CancellationToken cancellationToken = default)
    {
        if (_fileLogger != null)
        {
            var status = result.Success ? "PASSED" : $"FAILED at {result.FailedStep?.StepId}";
            await _fileLogger.LogInfoAsync(
                $"[PREREQ:{result.CorrelationId}] {capabilityName} prerequisites {status} " +
                $"({result.TotalDuration.TotalMilliseconds:F0}ms, {result.Steps.Count} steps)",
                cancellationToken);
        }
    }
}
