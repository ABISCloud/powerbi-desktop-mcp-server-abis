using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Services.Documentation.Enrichment;

public sealed class DataQualityAnalyzer
{
    private readonly AutodocEnrichmentConfig _config;

    public DataQualityAnalyzer(AutodocEnrichmentConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _config.ValidateOrThrow();
    }

    public DataQualityAnalysisResult Analyze(Model model)
    {
        if (model == null) throw new ArgumentNullException(nameof(model));

        var tables = model.Tables.Cast<Table>().ToList();

        var columnsTotal = tables.Sum(t => t.Columns.Count);
        var tablesWithoutDescription = tables.Count(t => string.IsNullOrWhiteSpace(t.Description));
        var columnsWithoutDescription = tables.Sum(t => t.Columns.Cast<Column>().Count(c => string.IsNullOrWhiteSpace(c.Description)));
        var tablesWithoutKeys = tables.Count(t => !t.Columns.Cast<Column>().Any(c => c.IsKey));

        var relationships = model.Relationships.Cast<SingleColumnRelationship>().ToList();
        var typeMismatches = relationships.Count(r => r.FromColumn?.DataType != r.ToColumn?.DataType);

        var cheap = new DataQualityCheapChecks
        {
            TablesTotal = tables.Count,
            TablesWithoutDescription = tablesWithoutDescription,
            ColumnsTotal = columnsTotal,
            ColumnsWithoutDescription = columnsWithoutDescription,
            TablesWithoutKeys = tablesWithoutKeys,
            RelationshipCount = relationships.Count,
            RelationshipTypeMismatches = typeMismatches
        };

        AnalysisAvailability expensiveAvailability;
        if (!_config.Features.EnableExpensiveDataQualityChecks)
        {
            expensiveAvailability = AnalysisAvailability.Skipped("Expensive data quality checks are disabled by enrichment config (features.enableExpensiveDataQualityChecks=false).");
        }
        else
        {
            // This server does not currently implement DAX/DMV execution. Do not fall back to heuristics.
            expensiveAvailability = AnalysisAvailability.NotAvailable("Expensive data quality checks require DAX/DMV execution capability, which is not implemented in this server.");
        }

        return new DataQualityAnalysisResult
        {
            Availability = AnalysisAvailability.Available(),
            CheapChecks = cheap,
            ExpensiveNullChecksAvailability = expensiveAvailability,
            Notes = "Cheap checks are metadata-based. Null% checks are not computed unless an execution capability is implemented and enabled."
        };
    }
}
