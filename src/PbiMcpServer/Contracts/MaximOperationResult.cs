namespace PbiMcpServer.Contracts;

/// <summary>
/// Concise tool response from Maxim orchestration pipeline
/// Designed for MCP client consumption - stable schema, minimal verbosity
/// </summary>
public record MaximOperationResult(
    // Guidance
    GuidanceResult Guidance,
    
    // Enforcement
    EnforcementResult Enforcement,
    
    // Execution
    ExecutionResult Execution,
    
    // AutoFix
    AutoFixResult AutoFix,
    
    // Metadata
    string CorrelationId,
    OperationStatus Status,
    string Summary,                            // One-line summary for client
    int ErrorsCount,                           // Count only (not full list)
    int WarningsCount,                         // Count only (not full list)
    bool ModelRolledBack,                      // True if RefreshModel() was called
    
    // Optional debug block (gated by config)
    DebugDetails? Debug                        // Only included if debug mode enabled
);

/// <summary>
/// Guidance result with impact assessment (not confidence)
/// </summary>
public record GuidanceResult(
    DecisionImpact Impact,                     // Low/Medium/High
    int? ImpactScore,                          // Optional 1-10 scale
    double? ConfidenceHint,                    // Optional heuristic (non-authoritative, gated by config)
    List<string>? NextThinkingBlocks           // Advisory suggestions
);

// Note: ConfidenceHint is only computed and included if `maxim.enableConfidenceHint=true` in config.
// This prevents misuse of heuristic signals as authoritative confidence scores.

/// <summary>
/// Rich diagnostic record for journal/audit trail
/// Contains full details, before/after snapshots, all fixes, etc.
/// </summary>
public record OperationJournalEntry(
    DecisionContext Request,
    MaximOperationResult Result,
    Dictionary<string, object>? FullEnforcementDetails,
    Dictionary<string, object>? FullExecutionDetails,
    Dictionary<string, object>? FullAutoFixDetails,
    List<LearnedRuleSuggestion>? LearnedRules,
    DateTime Timestamp,
    string CorrelationId
);

/// <summary>
/// Debug details block (only included in tool response if debug mode enabled)
/// </summary>
public record DebugDetails(
    Dictionary<string, object>? GuidanceDetails,
    Dictionary<string, object>? EnforcementDetails,
    Dictionary<string, object>? ExecutionDetails,
    Dictionary<string, object>? AutoFixDetails,
    List<string>? TelemetryEvents
);

public enum OperationStatus
{
    Completed,
    Failed,
    Blocked,
    PartiallyCompleted
}

public record EnforcementResult(
    EnforcementStatus Status,
    List<RuleViolation>? Violations,
    List<RuleConflict>? Conflicts,              // With evidence payload
    List<RuleAdjustment>? ProposedAdjustments,
    List<AppliedRule>? AppliedRules,            // Rules that were applied
    ValidationResult? ValidationResult,         // Detailed validation
    string? BlockingReason
);

public enum EnforcementStatus
{
    Valid,
    Violations,
    Conflicts,
    Blocked
}

public record RuleViolation(
    string RuleId,
    string Description,
    string? Fix
);

public record RuleConflict(
    ConflictType Type,
    string? RuleId1,
    string? RuleId2,
    string Description,
    ConflictEvidence Evidence,                 // REQUIRED evidence payload
    ConflictScope Scope,
    SuggestedResolution Resolution
);

public record ConflictEvidence(
    Dictionary<string, object> DifferingFields,
    string? ExpressionDifference,
    string? ObjectNameDifference,
    string? Context
);

public record ConflictScope(
    string ObjectType,
    string? ObjectName,
    string Operation
);

public enum ConflictType
{
    PolicyViolation,
    PolicyAmbiguity,
    RecommendationDisagreement,
    PolicyVsClient,
    PolicyVsRecommendation,
    RuleVsRule
}

public enum SuggestedResolution
{
    Enforce,
    AllowWithWarning,
    Escalate,
    AdjustRule
}

public record RuleAdjustment(
    string RuleId,
    string Description,
    string? ProposedChange
);

public record AppliedRule(
    string RuleId,
    string Description,
    bool WasEnforced
);

public record ValidationResult(
    bool IsValid,
    List<string>? ValidationMessages,
    Dictionary<string, object>? ValidationDetails
);

public record ExecutionResult(
    bool Success,
    string? ObjectName,
    string? ObjectType,
    Dictionary<string, object>? Changes,      // Before/after snapshot
    string? ErrorMessage,
    bool MutatedModel                         // CRITICAL: True if any TOM mutations occurred (even if Success=false)
);

public record AutoFixResult(
    bool Success,
    int RetryCount,
    List<AutoFix>? FixesApplied,                // Safe fixes auto-applied
    List<AutoFixSuggestion>? Suggestions,       // Unsafe fixes suggested
    List<LearnedRuleSuggestion>? RuleSuggestions, // Rules suggested from failures
    string? ErrorMessage,
    bool ShouldRollback                         // CRITICAL: True if orchestrator should call RefreshModel() (AutoFix service does NOT perform rollback)
);

public record AutoFix(
    string Type,
    string Category,                           // "Safe" or "Unsafe"
    string Description,
    string? Before,
    string? After
);

public record AutoFixSuggestion(
    string Type,
    string Description,
    string? ProposedFix,
    string Reason                              // Why it's unsafe to auto-apply
);

public record LearnedRuleSuggestion(
    string Id,
    string Description,
    string Pattern,
    string Fix,
    string? Context,
    string ErrorFingerprint                    // Hash of error pattern for deduplication
);

// Helper record for learning - strict schema with retention limits
public record OperationOutcome(
    string CorrelationId,
    string Operation,
    string ObjectType,
    bool ExecutionSuccess,
    bool AutoFixSuccess,
    string? ErrorFingerprint,                  // Hash of error message (not full message)
    List<string> ErrorTypes,                   // Categorized error types (not full messages)
    List<string> Warnings,
    DateTime Timestamp,
    // NOT stored: full expressions, full error messages, sensitive data
    // Retention: 90 days max, auto-cleanup
    Dictionary<string, string>? MinimalContext // Only non-sensitive context keys
);

public enum DecisionImpact
{
    Low,      // Localized change, minimal risk
    Medium,   // Moderate scope, some dependencies
    High      // Far-reaching, can break model, many dependencies
}

