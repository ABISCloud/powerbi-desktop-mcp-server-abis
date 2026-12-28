using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Services.Documentation.Enrichment;

public sealed class TechStackAnalyzer
{
    private readonly AutodocEnrichmentConfig _config;
    private readonly IReadOnlyDictionary<string, ConnectorDefinition> _byDisplayName;

    public TechStackAnalyzer(AutodocEnrichmentConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _config.ValidateOrThrow();

        _byDisplayName = _config.Connectors.Definitions
            .ToDictionary(d => d.DisplayName, d => d, StringComparer.OrdinalIgnoreCase);
    }

    public TechStackAnalysisResult Analyze(IReadOnlyList<DataSourceInfo>? dataSources)
    {
        if (dataSources == null)
        {
            return new TechStackAnalysisResult
            {
                Availability = AnalysisAvailability.NotAvailable("Data sources were not provided to tech stack analyzer."),
                ConnectorLibraryVersion = _config.Connectors.LibraryVersion,
                ArchitectureProfile = "Unknown",
                Connectors = Array.Empty<TechStackConnectorSummary>()
            };
        }

        if (dataSources.Count == 0)
        {
            return new TechStackAnalysisResult
            {
                Availability = AnalysisAvailability.NotAvailable("No Power Query data sources were detected from model partitions."),
                ConnectorLibraryVersion = _config.Connectors.LibraryVersion,
                ArchitectureProfile = "Unknown",
                Connectors = Array.Empty<TechStackConnectorSummary>()
            };
        }

        var connectors = dataSources
            .GroupBy(d => d.SourceType, StringComparer.OrdinalIgnoreCase)
            .Select(g => BuildConnectorSummary(g.Key, g))
            .OrderByDescending(c => c.TablesCount)
            .ThenBy(c => c.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var architectureProfile = InferArchitectureProfile(connectors);

        return new TechStackAnalysisResult
        {
            Availability = AnalysisAvailability.Available(),
            ConnectorLibraryVersion = _config.Connectors.LibraryVersion,
            ArchitectureProfile = architectureProfile,
            Connectors = connectors
        };
    }

    private TechStackConnectorSummary BuildConnectorSummary(string displayName, IEnumerable<DataSourceInfo> sources)
    {
        if (!_byDisplayName.TryGetValue(displayName, out var def))
        {
            throw new InvalidOperationException($"Connector '{displayName}' is present in extracted data sources but is not defined in enrichment config connectors library.");
        }

        var tables = sources
            .Select(s => s.TableName)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new TechStackConnectorSummary
        {
            DisplayName = def.DisplayName,
            Deployment = def.Deployment,
            Category = def.Category,
            RequiresGateway = def.RequiresGateway,
            SupportsDirectQuery = def.SupportsDirectQuery,
            TablesCount = tables.Count,
            Tables = tables
        };
    }

    private static string InferArchitectureProfile(IReadOnlyList<TechStackConnectorSummary> connectors)
    {
        var anyCloud = connectors.Any(c => c.Deployment.Equals("Cloud", StringComparison.OrdinalIgnoreCase));
        var anyOnPrem = connectors.Any(c => c.Deployment.Equals("On-Premises", StringComparison.OrdinalIgnoreCase));
        var anyGateway = connectors.Any(c => c.RequiresGateway);

        if (anyCloud && (anyOnPrem || anyGateway))
        {
            return "Hybrid";
        }

        if (anyCloud)
        {
            return "Cloud";
        }

        if (anyOnPrem || anyGateway)
        {
            return "On-Premises";
        }

        return "Unknown";
    }
}
