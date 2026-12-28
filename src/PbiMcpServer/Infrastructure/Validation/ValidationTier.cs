namespace PbiMcpServer.Infrastructure.Validation;

/// <summary>
/// Validation tier classification for expression validation.
/// 
/// Tiers represent different levels of validation guarantees:
/// - Tier 0: Fast, structural checks (always available, zero side effects)
/// - Tier 1: Authoritative parse & bind (model-bound, requires connection)
/// - Tier 2: Offline syntactic analysis (optional, non-authoritative, future)
/// </summary>
public enum ValidationTier
{
    /// <summary>
    /// Tier 0 - Structural/Contract Validation
    /// 
    /// Purpose: Fast, deterministic, zero-side-effects validation
    /// 
    /// Checks:
    /// - Empty expression
    /// - Forbidden keywords (DATATABLE, new M partitions)
    /// - VAR/RETURN structure
    /// - Scalar vs table misuse
    /// - ABIS rules (risk, model health, concurrency)
    /// - Balanced delimiters, quotes
    /// 
    /// Implementation: Regex + rule engine
    /// Availability: Always available, no model connection required
    /// Side Effects: None
    /// </summary>
    Structural = 0,

    /// <summary>
    /// Tier 1 - Authoritative Parse & Bind
    /// 
    /// Purpose: "Would the engine accept this?"
    /// 
    /// Checks:
    /// - Full syntax validation
    /// - Semantic binding
    /// - Name resolution
    /// - Context correctness
    /// 
    /// Implementation: TOM API (for DAX), model-bound validation
    /// Availability: Requires connected model
    /// Side Effects: Creates temporary objects (cleaned up)
    /// 
    /// Note: This tier is model-bound by design and cannot be made standalone.
    /// </summary>
    Authoritative = 1,

    /// <summary>
    /// Tier 2 - Offline Syntactic Analysis (Future)
    /// 
    /// Purpose: Better error messages, earlier feedback, offline validation
    /// 
    /// Checks:
    /// - Full parse tree generation
    /// - Richer error diagnostics
    /// - Language-agnostic tooling
    /// 
    /// Implementation: Optional parser libraries (e.g., pbi-parsers via subprocess)
    /// Availability: Optional, requires external dependencies
    /// Side Effects: None (read-only parsing)
    /// 
    /// Note: This tier is advisory only, never authoritative.
    /// Reserved for future implementation when concrete requirements emerge.
    /// </summary>
    OfflineParser = 2
}

/// <summary>
/// Validation tier capabilities and requirements
/// </summary>
public static class ValidationTierInfo
{
    /// <summary>
    /// Gets whether a tier requires model connection
    /// </summary>
    public static bool RequiresModelConnection(ValidationTier tier) => tier == ValidationTier.Authoritative;

    /// <summary>
    /// Gets whether a tier has side effects (creates temporary objects)
    /// </summary>
    public static bool HasSideEffects(ValidationTier tier) => tier == ValidationTier.Authoritative;

    /// <summary>
    /// Gets whether a tier is authoritative (definitive validation)
    /// </summary>
    public static bool IsAuthoritative(ValidationTier tier) => tier == ValidationTier.Authoritative;

    /// <summary>
    /// Gets whether a tier is always available (no external dependencies)
    /// </summary>
    public static bool IsAlwaysAvailable(ValidationTier tier) => tier == ValidationTier.Structural;

    /// <summary>
    /// Gets the display name for a validation tier
    /// </summary>
    public static string GetDisplayName(ValidationTier tier) => tier switch
    {
        ValidationTier.Structural => "Structural/Contract Validation",
        ValidationTier.Authoritative => "Authoritative Parse & Bind (TOM)",
        ValidationTier.OfflineParser => "Offline Syntactic Analysis",
        _ => tier.ToString()
    };
}

