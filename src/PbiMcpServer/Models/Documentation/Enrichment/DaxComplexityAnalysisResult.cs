using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Models.Documentation.Enrichment;

public sealed class DaxComplexityAnalysisResult
{
    public required AnalysisAvailability Availability { get; init; }

    public string ScoreLabel { get; init; } = "Comparative";

    public string? Notes { get; init; }

    public int TotalMeasures { get; init; }

    public int MeasuresAnalyzed { get; init; }

    public IReadOnlyList<DaxMeasureComplexity> Measures { get; init; } = Array.Empty<DaxMeasureComplexity>();

    public DaxComplexityDistribution Distribution { get; init; } = new();

    public IReadOnlyList<DaxPatternSummary> Patterns { get; init; } = Array.Empty<DaxPatternSummary>();
}

public sealed class DaxMeasureComplexity
{
    public required string MeasureName { get; init; }

    public required string TableName { get; init; }

    public required int Score { get; init; }

    public required string Level { get; init; }

    public IReadOnlyList<string> PatternsDetected { get; init; } = Array.Empty<string>();

    public string? Recommendation { get; init; }
}

public sealed class DaxComplexityDistribution
{
    public int Low { get; init; }
    public int Medium { get; init; }
    public int High { get; init; }
}

public sealed class DaxPatternSummary
{
    public required string PatternId { get; init; }

    public required int Count { get; init; }

    public required int Weight { get; init; }

    public required string Rationale { get; init; }
}
