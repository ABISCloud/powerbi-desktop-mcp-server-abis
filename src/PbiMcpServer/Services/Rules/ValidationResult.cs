using System.Collections.Generic;

namespace PbiMcpServer.Services.Rules;

/// <summary>
/// Result of architectural rule validation (ABIS Rules Integration)
/// Note: This is different from PbiMcpServer.Contracts.ValidationResult
/// </summary>
public class ArchitecturalValidationResult
{
    public bool IsValid { get; set; }
    public List<string> Errors { get; set; } = new List<string>();
    public List<string> Warnings { get; set; } = new List<string>();

    public ArchitecturalValidationResult(bool isValid, List<string> errors, List<string> warnings)
    {
        IsValid = isValid;
        Errors = errors;
        Warnings = warnings;
    }
}

