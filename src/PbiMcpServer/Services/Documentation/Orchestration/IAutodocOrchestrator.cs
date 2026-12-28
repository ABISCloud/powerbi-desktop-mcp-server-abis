using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Services.Documentation.Orchestration;

/// <summary>
/// Orchestrator interface for coordinating all autodoc phases
/// </summary>
public interface IAutodocOrchestrator
{
    /// <summary>
    /// Generates documentation for the connected Power BI model.
    /// </summary>
    /// <param name="request">Documentation request configuration</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Result containing generated documentation</returns>
    Task<AutodocResult> GenerateDocumentationAsync(
        AutodocRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Generates documentation for the connected Power BI model with progress reporting.
    /// </summary>
    /// <param name="request">Documentation request configuration</param>
    /// <param name="progressReporter">Progress reporter for sending updates to the client</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Result containing generated documentation</returns>
    Task<AutodocResult> GenerateDocumentationAsync(
        AutodocRequest request,
        IProgressReporter progressReporter,
        CancellationToken cancellationToken = default);
}
