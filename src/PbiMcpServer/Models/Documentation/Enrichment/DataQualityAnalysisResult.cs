using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Models.Documentation.Enrichment;

public sealed class DataQualityAnalysisResult
{
    public required AnalysisAvailability Availability { get; init; }

    public required DataQualityCheapChecks CheapChecks { get; init; }

    public required AnalysisAvailability ExpensiveNullChecksAvailability { get; init; }

    public string ScoreLabel { get; init; } = "Comparative";

    public string? Notes { get; init; }
}

public sealed class DataQualityCheapChecks
{
    public int TablesTotal { get; init; }

    public int TablesWithoutDescription { get; init; }

    public int ColumnsTotal { get; init; }

    public int ColumnsWithoutDescription { get; init; }

    public int TablesWithoutKeys { get; init; }

    public int RelationshipCount { get; init; }

    public int RelationshipTypeMismatches { get; init; }
}
