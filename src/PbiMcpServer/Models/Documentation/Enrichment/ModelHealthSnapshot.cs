using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Models.Documentation.Enrichment;

public sealed class ModelHealthSnapshot
{
    public required AnalysisAvailability Availability { get; init; }

    public IReadOnlyList<ModelHealthAction> TopActions { get; init; } = Array.Empty<ModelHealthAction>();

    public required ModelHealthRollup Rollup { get; init; }
}

public sealed class ModelHealthAction
{
    public required string Priority { get; init; }

    public required string Confidence { get; init; }

    public required string ImpactType { get; init; }

    public required string WhyYouShouldCare { get; init; }

    public string? Evidence { get; init; }
}

public sealed class ModelHealthRollup
{
    public string UnusedObjectsCounts { get; init; } = "NotAvailable";

    public string ComplexityDistributionCounts { get; init; } = "NotAvailable";

    public string DataQualityRedFlagsCounts { get; init; } = "NotAvailable";

    public string TechStackRiskCategory { get; init; } = "NotAvailable";
}
