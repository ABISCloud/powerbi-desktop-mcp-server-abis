using System.Text.RegularExpressions;

namespace PbiMcpServer.Models.Documentation.Enrichment;

public sealed class AutodocEnrichmentConfig
{
    public required string Version { get; init; }

    public required EnrichmentFeatures Features { get; init; }

    public required EnrichmentBudgets Budgets { get; init; }

    public required EnrichmentThresholds Thresholds { get; init; }

    public required EnrichmentScoring Scoring { get; init; }

    public required ConnectorLibrary Connectors { get; init; }

    public void ValidateOrThrow()
    {
        if (string.IsNullOrWhiteSpace(Version))
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'version' is required.");
        }

        Features.ValidateOrThrow();
        Budgets.ValidateOrThrow();
        Thresholds.ValidateOrThrow();
        Scoring.ValidateOrThrow();
        Connectors.ValidateOrThrow();
    }
}

public sealed class EnrichmentFeatures
{
    public required bool EnableHeuristicEstimates { get; init; }

    public required bool EnableExpensiveDataQualityChecks { get; init; }

    public void ValidateOrThrow()
    {
        // No additional validation.
    }
}

public enum BudgetOverflowPolicy
{
    Skip = 0,
    SampleFirstN = 1
}

public sealed class EnrichmentBudgets
{
    public required int MaxMeasuresForDaxComplexity { get; init; }

    public required BudgetOverflowPolicy DaxComplexityOverflowPolicy { get; init; }

    public required int MaxTablesForDataQuality { get; init; }

    public required int MaxColumnsPerTableForDataQuality { get; init; }

    public required BudgetOverflowPolicy DataQualityOverflowPolicy { get; init; }

    public void ValidateOrThrow()
    {
        if (MaxMeasuresForDaxComplexity <= 0)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'budgets.maxMeasuresForDaxComplexity' must be > 0.");
        }

        if (MaxTablesForDataQuality <= 0)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'budgets.maxTablesForDataQuality' must be > 0.");
        }

        if (MaxColumnsPerTableForDataQuality <= 0)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'budgets.maxColumnsPerTableForDataQuality' must be > 0.");
        }
    }
}

public sealed class EnrichmentThresholds
{
    public required double NullPctRed { get; init; }

    public required double NullPctAmber { get; init; }

    public void ValidateOrThrow()
    {
        if (NullPctRed is < 0 or > 1)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'thresholds.nullPctRed' must be between 0 and 1.");
        }

        if (NullPctAmber is < 0 or > 1)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'thresholds.nullPctAmber' must be between 0 and 1.");
        }

        if (NullPctAmber > NullPctRed)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'thresholds.nullPctAmber' must be <= 'thresholds.nullPctRed'.");
        }
    }
}

public sealed class EnrichmentScoring
{
    public required ComparativeScoreBands ComparativeBands { get; init; }

    public required IReadOnlyList<DaxPatternWeight> DaxPatternWeights { get; init; }

    public void ValidateOrThrow()
    {
        ComparativeBands.ValidateOrThrow();

        if (DaxPatternWeights == null || DaxPatternWeights.Count == 0)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'scoring.daxPatternWeights' must contain at least one pattern.");
        }

        foreach (var p in DaxPatternWeights)
        {
            p.ValidateOrThrow();
        }
    }
}

public sealed class ComparativeScoreBands
{
    public required int LowMaxInclusive { get; init; }

    public required int MediumMaxInclusive { get; init; }

    public required int HighMinInclusive { get; init; }

    public void ValidateOrThrow()
    {
        if (LowMaxInclusive < 0)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'scoring.comparativeBands.lowMaxInclusive' must be >= 0.");
        }

        if (MediumMaxInclusive < LowMaxInclusive)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'scoring.comparativeBands.mediumMaxInclusive' must be >= lowMaxInclusive.");
        }

        if (HighMinInclusive <= MediumMaxInclusive)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'scoring.comparativeBands.highMinInclusive' must be > mediumMaxInclusive.");
        }
    }
}

public sealed class DaxPatternWeight
{
    public required string PatternId { get; init; }

    public required string Regex { get; init; }

    public required int Weight { get; init; }

    public required string Rationale { get; init; }

    public void ValidateOrThrow()
    {
        if (string.IsNullOrWhiteSpace(PatternId))
        {
            throw new InvalidOperationException("Enrichment config is invalid: dax pattern 'patternId' is required.");
        }

        if (string.IsNullOrWhiteSpace(Regex))
        {
            throw new InvalidOperationException($"Enrichment config is invalid: dax pattern '{PatternId}' is missing 'regex'.");
        }

        try
        {
            _ = new Regex(Regex, RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Enrichment config is invalid: dax pattern '{PatternId}' has invalid regex: {ex.Message}", ex);
        }

        if (Weight <= 0)
        {
            throw new InvalidOperationException($"Enrichment config is invalid: dax pattern '{PatternId}' has non-positive weight.");
        }

        if (string.IsNullOrWhiteSpace(Rationale))
        {
            throw new InvalidOperationException($"Enrichment config is invalid: dax pattern '{PatternId}' is missing 'rationale'.");
        }
    }
}

public sealed class ConnectorLibrary
{
    public required string LibraryVersion { get; init; }

    public required IReadOnlyList<ConnectorDefinition> Definitions { get; init; }

    public void ValidateOrThrow()
    {
        if (string.IsNullOrWhiteSpace(LibraryVersion))
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'connectors.libraryVersion' is required.");
        }

        if (Definitions == null || Definitions.Count == 0)
        {
            throw new InvalidOperationException("Enrichment config is invalid: 'connectors.definitions' must contain at least one connector.");
        }

        foreach (var d in Definitions)
        {
            d.ValidateOrThrow();
        }

        var duplicateIds = Definitions
            .GroupBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();

        if (duplicateIds.Count > 0)
        {
            throw new InvalidOperationException("Enrichment config is invalid: duplicate connector ids: " + string.Join(", ", duplicateIds));
        }
    }
}

public sealed class ConnectorDefinition
{
    public required string Id { get; init; }

    public required string DisplayName { get; init; }

    public required string Deployment { get; init; }

    public required string Category { get; init; }

    public required bool SupportsDirectQuery { get; init; }

    public required bool RequiresGateway { get; init; }

    public required IReadOnlyList<ConnectorPattern> Patterns { get; init; }

    public void ValidateOrThrow()
    {
        if (string.IsNullOrWhiteSpace(Id))
        {
            throw new InvalidOperationException("Enrichment config is invalid: connector 'id' is required.");
        }

        if (string.IsNullOrWhiteSpace(DisplayName))
        {
            throw new InvalidOperationException($"Enrichment config is invalid: connector '{Id}' is missing 'displayName'.");
        }

        if (string.IsNullOrWhiteSpace(Deployment))
        {
            throw new InvalidOperationException($"Enrichment config is invalid: connector '{Id}' is missing 'deployment'.");
        }

        if (string.IsNullOrWhiteSpace(Category))
        {
            throw new InvalidOperationException($"Enrichment config is invalid: connector '{Id}' is missing 'category'.");
        }

        if (Patterns == null || Patterns.Count == 0)
        {
            throw new InvalidOperationException($"Enrichment config is invalid: connector '{Id}' must define at least one pattern.");
        }

        foreach (var p in Patterns)
        {
            p.ValidateOrThrow(Id);
        }
    }
}

public sealed class ConnectorPattern
{
    public required string Regex { get; init; }

    public required string TargetGroup { get; init; }

    public string? DatabaseGroup { get; init; }

    public string? AuthMethod { get; init; }

    public void ValidateOrThrow(string connectorId)
    {
        if (string.IsNullOrWhiteSpace(Regex))
        {
            throw new InvalidOperationException($"Enrichment config is invalid: connector '{connectorId}' pattern is missing 'regex'.");
        }

        try
        {
            _ = new Regex(Regex, RegexOptions.IgnoreCase | RegexOptions.Compiled);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Enrichment config is invalid: connector '{connectorId}' has invalid regex: {ex.Message}", ex);
        }

        if (string.IsNullOrWhiteSpace(TargetGroup))
        {
            throw new InvalidOperationException($"Enrichment config is invalid: connector '{connectorId}' pattern is missing 'targetGroup'.");
        }
    }
}
