namespace PbiMcpServer.Models.Documentation.Domain;

/// <summary>
/// Compliance assessment result
/// </summary>
public class ComplianceAssessment
{
    public Dictionary<string, ComplianceStatus> Regulations { get; } = new();
    public bool HasRowLevelSecurity { get; set; }
    public bool HasAuditTrail { get; set; }
    public string DataIntegrityLevel { get; set; } = string.Empty;
    public List<string> Gaps { get; } = new();
    public List<string> Recommendations { get; } = new();
}

/// <summary>
/// Status of a compliance requirement
/// </summary>
public class ComplianceStatus
{
    public string Requirement { get; set; } = string.Empty;
    public ComplianceReadiness Status { get; set; } = ComplianceReadiness.RequiresValidation;
    public string? Gap { get; set; }
    public string? Action { get; set; }
    public string? EvidenceRequired { get; set; }
}

public enum ComplianceReadiness
{
    SignalsDetected,
    GapsIdentified,
    RequiresValidation,
    NotApplicable
}
