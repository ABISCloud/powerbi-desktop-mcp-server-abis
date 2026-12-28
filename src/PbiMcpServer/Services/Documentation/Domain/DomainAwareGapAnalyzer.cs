using System;
using System.Collections.Generic;
using System.Linq;
using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Domain;

/// <summary>
/// Domain-aware gap analysis that reports actual missing items instead of template warnings.
/// </summary>
public class DomainAwareGapAnalyzer
{
    private readonly PowerQuerySourceScanner _scanner;

    public DomainAwareGapAnalyzer(PowerQuerySourceScanner scanner)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
    }

    public GapAnalysisResult AnalyzeAll(ModelMetadata metadata, DomainDetectionResult domain, IDictionary<string, string>? mCodeByTable = null)
    {
        if (metadata == null) throw new ArgumentNullException(nameof(metadata));
        if (domain == null) throw new ArgumentNullException(nameof(domain));

        return new GapAnalysisResult
        {
            Descriptions = AnalyzeDescriptions(metadata),
            Measures = AnalyzeMeasures(metadata, domain),
            Dates = AnalyzeDates(metadata),
            Refresh = AnalyzeRefresh(metadata, mCodeByTable),
            Security = AnalyzeSecurity(domain)
        };
    }

    public DescriptionGapResult AnalyzeDescriptions(ModelMetadata metadata)
    {
        var tables = metadata.Tables;
        var missing = tables.Where(t => string.IsNullOrWhiteSpace(t.Description)).Select(t => t.Name).ToList();
        var covered = tables.Count - missing.Count;
        var coveragePct = tables.Count == 0 ? 0 : 100.0 * covered / tables.Count;

        return new DescriptionGapResult
        {
            GapType = "Missing Descriptions",
            Severity = missing.Any() ? "Medium" : "Low",
            AffectedTables = missing,
            Count = missing.Count,
            Total = tables.Count,
            CoveragePct = coveragePct,
            Action = "Add descriptions to improve documentation",
            EstimatedTimeMinutes = missing.Count * 5
        };
    }

    public MeasureGapResult AnalyzeMeasures(ModelMetadata metadata, DomainDetectionResult domain)
    {
        var framework = DomainFrameworks.GetByDomainId(domain.Industry);
        var recommended = framework.RecommendedMeasures;
        var existing = metadata.Tables.SelectMany(t => t.Measures).ToList();

        var missing = new List<string>();
        foreach (var rec in recommended)
        {
            var exists = existing.Any(m => m.Name.Equals(rec.Name, StringComparison.OrdinalIgnoreCase));
            if (!exists)
                missing.Add(rec.Name);
        }

        return new MeasureGapResult
        {
            GapType = "Missing Measures",
            Severity = missing.Any() ? "High" : "Low",
            Implemented = existing.Count,
            RecommendedByFramework = recommended.Count,
            Missing = missing,
            Action = "Create recommended measures for dashboards",
            EstimatedTimeMinutes = missing.Count * 10
        };
    }

    public DateConfigGapResult AnalyzeDates(ModelMetadata metadata)
    {
        var dateTables = metadata.Tables.Where(t => t.Name.Contains("date", StringComparison.OrdinalIgnoreCase) ||
                                                    t.Name.Contains("datum", StringComparison.OrdinalIgnoreCase)).ToList();

        // No explicit flags in ModelMetadata, report presence only.
        return new DateConfigGapResult
        {
            GapType = "Date Table Configuration",
            Severity = dateTables.Any() ? "Low" : "Medium",
            DateTablesDetected = dateTables.Count,
            Actions = dateTables.Any()
                ? new List<string> { "Validate Date table marked and has hierarchies" }
                : new List<string> { "Add a dedicated Date table" },
            EstimatedTimeMinutes = dateTables.Any() ? 20 : 40
        };
    }

    public RefreshGapResult AnalyzeRefresh(ModelMetadata metadata, IDictionary<string, string>? mCodeByTable)
    {
        var sources = mCodeByTable != null
            ? mCodeByTable.Select(kvp => new { Table = kvp.Key, M = kvp.Value })
            : metadata.Tables.SelectMany(t => t.Partitions.Select(p => new { Table = t.Name, M = p.MExpression ?? string.Empty }));

        var withMetadata = 0;
        var needing = 0;
        foreach (var entry in sources)
        {
            if (string.IsNullOrWhiteSpace(entry.M))
                continue;

            if (entry.M.Contains("// Refresh:", StringComparison.OrdinalIgnoreCase) ||
                entry.M.Contains("// Metadata:", StringComparison.OrdinalIgnoreCase))
            {
                withMetadata++;
            }
            else
            {
                needing++;
            }
        }

        return new RefreshGapResult
        {
            GapType = "Refresh Documentation",
            Severity = needing > 0 ? "Medium" : "Low",
            TablesDocumented = withMetadata,
            TablesNeedingDocs = needing,
            Action = "Add refresh metadata comments to M-code",
            EstimatedTimeMinutes = needing * 3
        };
    }

    public SecurityGapResult AnalyzeSecurity(DomainDetectionResult domain)
    {
        var framework = DomainFrameworks.GetByDomainId(domain.Industry);
        var recommendsRls = framework.Governance.RlsRecommended;

        return new SecurityGapResult
        {
            GapType = "Row-Level Security",
            Severity = recommendsRls ? "High" : "Low",
            Implemented = false, // TOM roles not available in ModelMetadata contract
            FrameworkRecommends = recommendsRls,
            Action = "Implement RLS by business role/region",
            EstimatedTimeMinutes = recommendsRls ? 120 : 0
        };
    }
}

public class GapAnalysisResult
{
    public DescriptionGapResult Descriptions { get; set; } = new();
    public MeasureGapResult Measures { get; set; } = new();
    public DateConfigGapResult Dates { get; set; } = new();
    public RefreshGapResult Refresh { get; set; } = new();
    public SecurityGapResult Security { get; set; } = new();
}

public class DescriptionGapResult
{
    public string GapType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public IList<string> AffectedTables { get; set; } = new List<string>();
    public int Count { get; set; }
    public int Total { get; set; }
    public double CoveragePct { get; set; }
    public string Action { get; set; } = string.Empty;
    public int EstimatedTimeMinutes { get; set; }
}

public class MeasureGapResult
{
    public string GapType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public int Implemented { get; set; }
    public int RecommendedByFramework { get; set; }
    public IList<string> Missing { get; set; } = new List<string>();
    public string Action { get; set; } = string.Empty;
    public int EstimatedTimeMinutes { get; set; }
}

public class DateConfigGapResult
{
    public string GapType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public int DateTablesDetected { get; set; }
    public IList<string> Actions { get; set; } = new List<string>();
    public int EstimatedTimeMinutes { get; set; }
}

public class RefreshGapResult
{
    public string GapType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public int TablesDocumented { get; set; }
    public int TablesNeedingDocs { get; set; }
    public string Action { get; set; } = string.Empty;
    public int EstimatedTimeMinutes { get; set; }
}

public class SecurityGapResult
{
    public string GapType { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public bool Implemented { get; set; }
    public bool FrameworkRecommends { get; set; }
    public string Action { get; set; } = string.Empty;
    public int EstimatedTimeMinutes { get; set; }
}
