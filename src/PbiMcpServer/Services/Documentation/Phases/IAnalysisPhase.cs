using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Interface for analysis phases
/// </summary>
public interface IAnalysisPhase
{
    string PhaseName { get; }
    int PhaseNumber { get; }
    
    Task<PhaseResult> ExecuteAsync(
        AnalysisContext context,
        CancellationToken cancellationToken = default);
}
