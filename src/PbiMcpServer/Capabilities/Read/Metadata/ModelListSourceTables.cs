using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.PowerQuery;

namespace PbiMcpServer.Capabilities.Read.Metadata;

public class ModelListSourceTables : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly TomConnectionManager _connectionManager;
    private readonly FileLogger? _logger;
    private readonly MExpressionSourceExtractor _sourceExtractor = new();

    public ModelListSourceTables(
        TomMetadataProvider metadataProvider,
        TomConnectionManager connectionManager,
        FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider ?? throw new ArgumentNullException(nameof(metadataProvider));
        _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
        _logger = logger;
    }

    public string Name => "model.listSourceTables";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Listing source tables from Power Query M expressions...", cancellationToken);

            var includeSnippet = ReadBool(parameters, "includeMExpressionSnippet") ?? false;
            var includeCalculatedTables = ReadBool(parameters, "includeCalculatedTables") ?? true;
            var includeColumnMappings = ReadBool(parameters, "includeColumnMappings") ?? false;

            var metadata = _metadataProvider.GetModelMetadata();
            var sourcesByKey = new Dictionary<string, SourceTableReference>(StringComparer.OrdinalIgnoreCase);
            var powerBiToSourceMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var calculatedTables = new List<CalculatedTableInfo>();

            foreach (var table in metadata.Tables)
            {
                var mExpression = table.Partitions
                    .Select(p => p.MExpression)
                    .FirstOrDefault(exp => !string.IsNullOrWhiteSpace(exp));

                if (!string.IsNullOrWhiteSpace(mExpression))
                {
                    var extracted = _sourceExtractor.ExtractAllSources(
                        mExpression,
                        includeSnippet,
                        includeColumnMappings);

                    foreach (var source in extracted.Sources)
                    {
                        var key = source.FullyQualifiedName ?? source.Name;
                        if (string.IsNullOrWhiteSpace(key))
                            continue;

                        if (!sourcesByKey.TryGetValue(key, out var existing))
                        {
                            source.ReferencedBy.Add(table.Name);
                            if (includeColumnMappings && extracted.ColumnMappings != null && extracted.ColumnMappings.Count > 0)
                            {
                                source.ColumnMappings = new Dictionary<string, string>(extracted.ColumnMappings, StringComparer.OrdinalIgnoreCase);
                            }
                            sourcesByKey[key] = source;
                            existing = source;
                        }
                        else
                        {
                            if (!existing.ReferencedBy.Contains(table.Name, StringComparer.OrdinalIgnoreCase))
                                existing.ReferencedBy.Add(table.Name);

                            if (includeColumnMappings && extracted.ColumnMappings != null && extracted.ColumnMappings.Count > 0)
                            {
                                existing.ColumnMappings ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                                foreach (var mapping in extracted.ColumnMappings)
                                {
                                    existing.ColumnMappings[mapping.Key] = mapping.Value;
                                }
                            }
                        }
                    }

                    var primarySource = extracted.Sources.FirstOrDefault();
                    if (primarySource != null)
                    {
                        var primaryKey = primarySource.FullyQualifiedName ?? primarySource.Name;
                        if (!string.IsNullOrWhiteSpace(primaryKey))
                            powerBiToSourceMap[table.Name] = primaryKey;
                    }

                    if (extracted.Sources.Count > 1)
                    {
                        var compositeKey = $"composite:{table.Name}";
                        if (!sourcesByKey.ContainsKey(compositeKey))
                        {
                            var components = extracted.Sources
                                .Select((s, index) => new SourceComponent
                                {
                                    Name = s.Name,
                                    Schema = s.Schema,
                                    Role = index == 0 ? "primary" : "joined"
                                })
                                .ToList();

                            sourcesByKey[compositeKey] = new SourceTableReference
                            {
                                Name = table.Name,
                                SourceType = "composite",
                                ReferencedBy = new List<string> { table.Name },
                                ParseStatus = DetermineCompositeStatus(extracted.Sources),
                                ParseConfidence = extracted.Sources.Min(s => s.ParseConfidence),
                                Sources = components
                            };
                        }
                    }
                }
            }

            if (includeCalculatedTables)
            {
                calculatedTables = GetCalculatedTables(metadata);
            }

            var sources = sourcesByKey.Values.ToList();
            var summary = BuildSummary(sources, calculatedTables);

            return new
            {
                sourceTables = sources,
                powerBiToSourceMap,
                calculatedTables,
                count = sources.Count,
                summary
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to list source tables: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to list source tables: {ex.Message}", ex);
        }
    }

    private List<CalculatedTableInfo> GetCalculatedTables(ModelMetadata metadata)
    {
        var server = _connectionManager.GetServer();
        var db = server.Databases.Cast<Database>().FirstOrDefault();
        if (db == null)
            throw new InvalidOperationException("No database found");

        var results = new List<CalculatedTableInfo>();
        foreach (var table in metadata.Tables)
        {
            var isMeasureGroup = table.Columns.Count == 0 && table.Measures.Count > 0;
            if (isMeasureGroup)
            {
                results.Add(new CalculatedTableInfo
                {
                    Name = table.Name,
                    Type = "measureGroup"
                });
                continue;
            }

            var tomTable = db.Model.Tables[table.Name];
            if (tomTable == null)
                continue;

            foreach (var partition in tomTable.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
            {
                if (partition.Source is CalculatedPartitionSource calcSource)
                {
                    results.Add(new CalculatedTableInfo
                    {
                        Name = table.Name,
                        Type = "calculated",
                        DaxExpression = calcSource.Expression
                    });
                    break;
                }
            }
        }

        return results;
    }

    private static string DetermineCompositeStatus(IEnumerable<SourceTableReference> sources)
    {
        if (sources.All(s => s.ParseStatus == "success"))
            return "success";
        if (sources.Any(s => s.ParseStatus == "failed"))
            return "partial";
        return "partial";
    }

    private static object BuildSummary(IReadOnlyCollection<SourceTableReference> sources, IReadOnlyCollection<CalculatedTableInfo> calculatedTables)
    {
        var bySourceType = sources
            .GroupBy(s => s.SourceType ?? "Unknown")
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var bySchema = sources
            .Where(s => !string.IsNullOrWhiteSpace(s.Schema))
            .GroupBy(s => s.Schema!)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var successCount = sources.Count(s => string.Equals(s.ParseStatus, "success", StringComparison.OrdinalIgnoreCase));
        var parseSuccessRate = sources.Count == 0 ? 0 : (double)successCount / sources.Count;

        return new
        {
            totalSourceTables = sources.Count,
            totalCalculatedTables = calculatedTables.Count,
            bySourceType,
            bySchema,
            parseSuccessRate
        };
    }

    private static bool? ReadBool(JsonElement? parameters, string propertyName)
    {
        if (parameters == null || parameters.Value.ValueKind != JsonValueKind.Object)
            return null;
        if (!parameters.Value.TryGetProperty(propertyName, out var prop))
            return null;
        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(prop.GetString(), out var parsed) => parsed,
            _ => null
        };
    }
}
