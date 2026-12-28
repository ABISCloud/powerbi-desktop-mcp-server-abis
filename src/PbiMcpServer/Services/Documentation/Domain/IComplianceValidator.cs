using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Domain;

/// <summary>
/// Interface for compliance validation
/// </summary>
public interface IComplianceValidator
{
    Task<ComplianceAssessment> AssessComplianceAsync(
        Model model,
        DomainDetectionResult domain,
        CancellationToken cancellationToken = default);
    
    bool Has21CfrPart11AuditTrail(Model model);
    bool HasRowLevelSecurity(Model model);
    string AssessDataIntegrity(Model model);
}
