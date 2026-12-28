using System.Collections.Generic;
using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Documentation.Domain;

/// <summary>
/// Validates compliance with domain-specific frameworks.
/// </summary>
public class ComplianceValidator : IComplianceValidator
{
    private readonly ILogger<ComplianceValidator>? _logger;

    public ComplianceValidator(ILogger<ComplianceValidator>? logger = null)
    {
        _logger = logger;
    }

    public Task<ComplianceAssessment> AssessComplianceAsync(
        Model model,
        DomainDetectionResult domain,
        CancellationToken cancellationToken = default)
    {
        var result = AssessComplianceCore(model, domain);
        return Task.FromResult(result);
    }

    private ComplianceAssessment AssessComplianceCore(Model model, DomainDetectionResult domain)
    {
        var assessment = new ComplianceAssessment
        {
            HasRowLevelSecurity = HasRowLevelSecurity(model),
            HasAuditTrail = Has21CfrPart11AuditTrail(model),
            DataIntegrityLevel = AssessDataIntegrity(model)
        };

        var framework = DomainFrameworks.GetByDomainId(domain.Industry);
        foreach (var fw in framework.ComplianceFrameworks)
        {
            var status = EvaluateFramework(fw, assessment);
            assessment.Regulations[fw.Name] = status;
        }

        foreach (var reg in assessment.Regulations.Values)
        {
            if (reg.Status != ComplianceReadiness.SignalsDetected && !string.IsNullOrEmpty(reg.Gap))
            {
                assessment.Gaps.Add($"{reg.Requirement}: {reg.Gap}");
            }
        }

        if (!assessment.HasRowLevelSecurity && framework.Governance.RlsRecommended)
        {
            assessment.Recommendations.Add("Implement row-level security (RLS) for data access control");
        }

        if (!assessment.HasAuditTrail)
        {
            assessment.Recommendations.Add("Add audit trail columns (CreatedBy, CreatedDate, ModifiedBy, ModifiedDate)");
        }

        return assessment;
    }
    
    public bool Has21CfrPart11AuditTrail(Model model)
    {
        // Check for audit trail columns (who, what, when, why)
        var tables = model.Tables.Cast<Table>().ToList();
        
        foreach (var table in tables)
        {
            var columns = table.Columns.Cast<Column>().Select(c => c.Name.ToLowerInvariant()).ToList();
            
            // Check for common audit trail patterns
            var hasWho = columns.Any(c => c.Contains("createdby") || c.Contains("modifiedby") || 
                                         c.Contains("user") || c.Contains("author"));
            var hasWhen = columns.Any(c => c.Contains("createddate") || c.Contains("modifieddate") || 
                                         c.Contains("timestamp") || c.Contains("date"));
            var hasWhat = columns.Any(c => c.Contains("action") || c.Contains("change") || 
                                         c.Contains("operation"));
            
            if (hasWho && hasWhen)
            {
                return true; // At least one table has audit trail
            }
        }

        return false;
    }

    public bool HasRowLevelSecurity(Model model)
    {
        if (model == null)
            return false;
        
        try
        {
            var roles = model.Roles;
            return roles != null && roles.Count > 0;
        }
        catch
        {
            // Model may not be fully initialized (e.g., in test scenarios)
            return false;
        }
    }

    public string AssessDataIntegrity(Model model)
    {
        var tables = model.Tables.Cast<Table>().ToList();
        var hasKeys = tables.Any(t => t.Columns.Cast<Column>().Any(c => c.IsKey));
        var hasRelationships = model.Relationships.Count > 0;
        var hasDescriptions = tables.Any(t => !string.IsNullOrWhiteSpace(t.Description));

        var score = 0;
        if (hasKeys) score++;
        if (hasRelationships) score++;
        if (hasDescriptions) score++;

        return score switch
        {
            3 => "High",
            2 => "Medium",
            1 => "Low",
            _ => "Basic"
        };
    }

    private string AssessAlcoaCompliance(Model model)
    {
        // ALCOA+ principles: Attributable, Legible, Contemporaneous, Original, Accurate, Complete, Consistent, Enduring, Available
        var hasAuditTrail = Has21CfrPart11AuditTrail(model);
        var hasRls = HasRowLevelSecurity(model);
        var hasDescriptions = model.Tables.Cast<Table>().Any(t => !string.IsNullOrWhiteSpace(t.Description));

        if (hasAuditTrail && hasRls && hasDescriptions)
            return "Met";
        
        if (hasAuditTrail || hasRls || hasDescriptions)
            return "Partial";
        
        return "Missing";
    }

    private ComplianceStatus EvaluateFramework(ComplianceFrameworkDef fw, ComplianceAssessment assessment)
    {
        // Minimal mapping: reuse existing signals and map to domain-specific frameworks
        var status = new ComplianceStatus
        {
            Requirement = fw.Name,
            Status = ComplianceReadiness.RequiresValidation,
            Gap = "Not fully assessed",
            Action = "Review controls and align with framework",
            EvidenceRequired = "Provide validation package for this framework."
        };

        if (fw.Name.Contains("21 CFR", StringComparison.OrdinalIgnoreCase) ||
            fw.Name.Contains("ALCOA", StringComparison.OrdinalIgnoreCase))
        {
            status.Status = assessment.HasAuditTrail ? ComplianceReadiness.SignalsDetected : ComplianceReadiness.RequiresValidation;
            status.Gap = assessment.HasAuditTrail ? null : "Audit trail columns not detected";
            status.Action = assessment.HasAuditTrail ? null : "Add audit trail columns (who, what, when, why)";
            status.EvidenceRequired = "Formal validation of audit trail workflows (signatures, timestamps, reason-for-change)";
        }
        else if (fw.Name.Contains("GMP", StringComparison.OrdinalIgnoreCase) ||
                 fw.Name.Contains("ISO 9001", StringComparison.OrdinalIgnoreCase))
        {
            status.Status = assessment.HasRowLevelSecurity ? ComplianceReadiness.SignalsDetected : ComplianceReadiness.RequiresValidation;
            status.Gap = assessment.HasRowLevelSecurity ? null : "Row-level security not implemented";
            status.Action = assessment.HasRowLevelSecurity ? null : "Implement RLS roles for data access control";
            status.EvidenceRequired = "Security role design, test evidence, and SOP references";
        }
        else if (fw.Name.Contains("Data Integrity", StringComparison.OrdinalIgnoreCase) ||
                 fw.Name.Contains("Integrity", StringComparison.OrdinalIgnoreCase))
        {
            status.Status = assessment.DataIntegrityLevel switch
            {
                "High" => ComplianceReadiness.SignalsDetected,
                "Medium" => ComplianceReadiness.GapsIdentified,
                _ => ComplianceReadiness.RequiresValidation
            };
            status.Gap = status.Status == ComplianceReadiness.SignalsDetected ? null : "Data integrity signals incomplete (keys/relationships/descriptions).";
            status.Action = status.Status == ComplianceReadiness.SignalsDetected ? null : "Add keys, relationships, and descriptions for critical tables.";
            status.EvidenceRequired = "Data lineage, SOPs, and validation of integrity controls";
        }
        else
        {
            status.Status = ComplianceReadiness.RequiresValidation;
            status.Gap = "Compliance cannot be determined from metadata alone.";
            status.EvidenceRequired = "Provide validation package for this framework.";
        }

        return status;
    }
}
