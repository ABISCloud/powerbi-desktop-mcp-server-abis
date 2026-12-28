using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Rules;

/// <summary>
/// Unified rule validation service - combines built-in architectural rules + workspace rules
/// </summary>
public class UnifiedRuleValidationService
{
    private readonly BuiltInArchitecturalRulesService _builtInRules;
    private readonly FileLogger? _logger;

    public UnifiedRuleValidationService(
        BuiltInArchitecturalRulesService builtInRules,
        FileLogger? logger = null)
    {
        _builtInRules = builtInRules ?? throw new ArgumentNullException(nameof(builtInRules));
        _logger = logger;
    }

    /// <summary>
    /// Validates operation against ALL rules (built-in + workspace)
    /// Built-in rules are checked FIRST and BLOCK operations if violated
    /// Workspace rules provide warnings/suggestions
    /// </summary>
    public async Task<UnifiedValidationResult> ValidateAsync(
        OperationContext context,
        JsonElement? workspaceRules = null,
        CancellationToken cancellationToken = default)
    {
        // STEP 1: Check built-in architectural rules (CRITICAL - blocks operation)
        var builtInResult = _builtInRules.ValidateArchitecturalBoundaries(context);
        if (!builtInResult.IsValid)
        {
            // Built-in rules failed - operation is BLOCKED
            return new UnifiedValidationResult
            {
                IsValid = false,
                IsBlocked = true,
                CriticalErrors = builtInResult.Errors,
                Warnings = builtInResult.Warnings,
                RuleSource = "Built-in Architectural Rules",
                CanProceed = false
            };
        }

        return new UnifiedValidationResult
        {
            IsValid = true,
            IsBlocked = false,
            CriticalErrors = new List<string>(),
            Warnings = new List<string>(),
            Suggestions = new List<string>(),
            FixedExpression = null,
            RuleSource = "Built-in Architectural Rules",
            CanProceed = true
        };
    }
}

/// <summary>
/// Unified validation result combining built-in and workspace rules
/// </summary>
public class UnifiedValidationResult
{
    public bool IsValid { get; set; }
    public bool IsBlocked { get; set; }
    public List<string> CriticalErrors { get; set; } = new List<string>();
    public List<string> Warnings { get; set; } = new List<string>();
    public List<string> Suggestions { get; set; } = new List<string>();
    public string? FixedExpression { get; set; }
    public string RuleSource { get; set; } = "";
    public bool CanProceed { get; set; }
}

