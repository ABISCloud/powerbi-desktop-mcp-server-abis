using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Models.Documentation.Enrichment;

public sealed class TechStackAnalysisResult
{
    public required AnalysisAvailability Availability { get; init; }

    public required string ConnectorLibraryVersion { get; init; }

    public required string ArchitectureProfile { get; init; }

    public IReadOnlyList<TechStackConnectorSummary> Connectors { get; init; } = Array.Empty<TechStackConnectorSummary>();

    public int UniqueConnectors => Connectors.Count;

    public int GatewayRequiredCount => Connectors.Count(c => c.RequiresGateway);

    public int DirectQueryCapableCount => Connectors.Count(c => c.SupportsDirectQuery);
}

public sealed class TechStackConnectorSummary
{
    public required string DisplayName { get; init; }

    public required string Deployment { get; init; }

    public required string Category { get; init; }

    public required bool RequiresGateway { get; init; }

    public required bool SupportsDirectQuery { get; init; }

    public required int TablesCount { get; init; }

    public IReadOnlyList<string> Tables { get; init; } = Array.Empty<string>();
}
