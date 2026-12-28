using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Models.Abis;
using PbiMcpServer.Services.Abis;

namespace PbiMcpServer.Capabilities.Analysis;

/// <summary>
/// When the ABIS bridge is available at startup, writes rich analytics (DMV stats, classifications,
/// TOM descriptions, optional BPA suggestions, DAX distinct samples, measure scalars) onto ABIS graph nodes.
/// Requires an active Power BI model connection and a valid ABIS workspace/graph (refreshed via abis slice).
/// </summary>
public sealed class ModelEnrichAbisGraph : IMcpCapability
{
    private static readonly string[] DefaultIncludes =
    {
        "model_summary",
        "dmv_table_stats",
        "dmv_column_stats",
        "classifications",
        "descriptions",
        "dax_distinct_samples",
        "measure_scalar_values",
    };

    private readonly IAbisGraphAnalyticsEnrichmentService _service;
    private readonly FileLogger? _logger;

    public ModelEnrichAbisGraph(IAbisGraphAnalyticsEnrichmentService service, FileLogger? logger = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _logger = logger;
    }

    public string Name => "model.enrichAbisGraph";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var options = ParseOptions(parameters);

        if (_logger != null)
            await _logger.LogInfoAsync(
                $"[enrich_abis_graph] Running with includes: {string.Join(", ", options.Includes)}",
                cancellationToken).ConfigureAwait(false);

        try
        {
            var result = await _service.RunAsync(options, cancellationToken).ConfigureAwait(false);

            if (!string.IsNullOrEmpty(result.Error))
            {
                if (IsWorkspaceContextMissingError(result.Error))
                {
                    return new
                    {
                        success = false,
                        errorType = "AbisWorkspaceContextMissing",
                        error = result.Error,
                        required_action =
                            "Call abis_list_workspaces to discover available workspaces, select the target workspace/graph in ABIS, then retry enrich_abis_graph. No fallback context is used.",
                    };
                }

                return new
                {
                    success = false,
                    error = result.Error,
                };
            }

            return new
            {
                success = result.Success,
                workspace_id = result.WorkspaceId,
                graph_id = result.GraphId,
                enrichments_written = result.EnrichmentsWritten,
                enrichments_skipped_unmapped = result.EnrichmentsSkippedUnmapped,
                batches_sent = result.BatchesSent,
                dmv_metafile = result.DmvMetafilePath,
                bpa = result.Bpa == null
                    ? null
                    : new
                    {
                        success = result.Bpa.Success,
                        enriched = result.Bpa.EnrichedCount,
                        skipped = result.Bpa.SkippedCount,
                        error = result.Bpa.Error,
                    },
                dax_sample_errors = result.DaxSampleErrors,
                note =
                    "BPA rows use agent hint analyze_best_practices (same as analyze_best_practices persist_suggestions). " +
                    "Other payloads use enrich_abis_graph. Column graph match uses name + tableName filters when present.",
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"[enrich_abis_graph] Failed: {ex.Message}", ex, cancellationToken).ConfigureAwait(false);

            return new
            {
                success = false,
                error = ex.Message,
            };
        }
    }

    private static bool IsWorkspaceContextMissingError(string error)
    {
        if (string.IsNullOrWhiteSpace(error))
            return false;

        return error.Contains("workspace context", StringComparison.OrdinalIgnoreCase) ||
               error.Contains("currentWorkspaceId", StringComparison.OrdinalIgnoreCase) ||
               error.Contains("currentGraphId", StringComparison.OrdinalIgnoreCase);
    }

    private static AbisGraphEnrichmentOptions ParseOptions(JsonElement? parameters)
    {
        var options = new AbisGraphEnrichmentOptions();

        if (!parameters.HasValue || parameters.Value.ValueKind != JsonValueKind.Object)
        {
            foreach (var k in DefaultIncludes)
                options.Includes.Add(k);
            return options;
        }

        var p = parameters.Value;
        if (p.TryGetProperty("includes", out var inc) && inc.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in inc.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String)
                {
                    var s = el.GetString();
                    if (!string.IsNullOrWhiteSpace(s))
                        options.Includes.Add(s.Trim());
                }
            }
        }

        if (options.Includes.Count == 0)
        {
            foreach (var k in DefaultIncludes)
                options.Includes.Add(k);
        }

        if (p.TryGetProperty("max_distinct_columns_total", out var md) && md.TryGetInt32(out var mdi) && mdi > 0)
            options.MaxDistinctColumnsTotal = Math.Min(mdi, 5000);

        if (p.TryGetProperty("distinct_values_per_column", out var dv) && dv.TryGetInt32(out var dvi) && dvi > 0)
            options.DistinctValuesPerColumn = Math.Min(dvi, 500);

        if (p.TryGetProperty("max_measures_scalar", out var mm) && mm.TryGetInt32(out var mmi) && mmi > 0)
            options.MaxMeasuresScalar = Math.Min(mmi, 200);

        if (p.TryGetProperty("max_column_dmv_nodes", out var mc) && mc.TryGetInt32(out var mci) && mci > 0)
            options.MaxColumnDmvNodes = Math.Min(mci, 2000);

        return options;
    }
}
