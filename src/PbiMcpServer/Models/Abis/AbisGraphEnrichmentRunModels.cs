namespace PbiMcpServer.Models.Abis;

/// <summary>
/// Options for a single <see cref="Services.Abis.AbisGraphAnalyticsEnrichmentService.RunAsync"/> run.
/// </summary>
public sealed class AbisGraphEnrichmentOptions
{
    /// <summary>
    /// Feature keys: dmv_table_stats, dmv_column_stats, classifications, descriptions,
    /// bpa_violations, dax_distinct_samples, measure_scalar_values, model_summary.
    /// </summary>
    public HashSet<string> Includes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public int MaxDistinctColumnsTotal { get; set; } = 600;

    public int DistinctValuesPerColumn { get; set; } = 100;

    public int MaxMeasuresScalar { get; set; } = 30;

    public int MaxColumnDmvNodes { get; set; } = 120;
}

/// <summary>
/// Outcome of an ABIS graph analytics enrichment run.
/// </summary>
public sealed class AbisGraphEnrichmentRunResult
{
    public bool Success { get; set; }
    public string? Error { get; set; }

    public string? WorkspaceId { get; set; }
    public string? GraphId { get; set; }

    public int EnrichmentsWritten { get; set; }
    public int EnrichmentsSkippedUnmapped { get; set; }
    public int BatchesSent { get; set; }

    public BpaEnrichmentSubResult? Bpa { get; set; }

    /// <summary>Path to the DATA_dmv_stats.json metafile written after DMV enrichment, or null if DMV was not included.</summary>
    public string? DmvMetafilePath { get; set; }

    public List<string> DaxSampleErrors { get; } = new();
}

public sealed class BpaEnrichmentSubResult
{
    public bool Success { get; set; }
    public int EnrichedCount { get; set; }
    public int SkippedCount { get; set; }
    public string? Error { get; set; }
}
