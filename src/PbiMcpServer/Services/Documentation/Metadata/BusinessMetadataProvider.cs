using System.Text.Json;
using PbiMcpServer.Infrastructure.Resources;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Metadata;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Documentation.Metadata;

public interface IBusinessMetadataProvider
{
    TableMetadata? GetTableMetadata(string tableName);
    ColumnMetadata? GetColumnMetadata(string tableName, string columnName);
    ReportMetadata? GetReportMetadata(string? reportName);
    ReportPageMetadata? GetReportPage(string? reportName, string pageName);
    DescriptionCoverage CalculateDescriptionCoverage(IEnumerable<TableAnalysis> tables);
    ReportCompleteness CalculateReportCompleteness(bool hasToonSlice, int? pageCount = null, int? visualCount = null, bool hasMetadata = false);
    string? LoadError { get; }
}

/// <summary>
/// Loads and serves business semantics metadata from a JSON dictionary.
/// </summary>
public class BusinessMetadataProvider : IBusinessMetadataProvider
{
    private const string EmbeddedResourceName = "PbiMcpServer.Assets.Metadata.business_semantics.json";

    private readonly ILogger<BusinessMetadataProvider>? _logger;

    private static readonly object CacheLock = new();
    private static BusinessMetadata? _cachedMetadata;
    private static string? _cachedError;

    public string? LoadError => _cachedError;

    public BusinessMetadataProvider(string? metadataPath = null, ILogger<BusinessMetadataProvider>? logger = null)
    {
        _logger = logger;

        if (!string.IsNullOrWhiteSpace(metadataPath))
        {
            throw new InvalidOperationException("File path loading for business semantics is disabled; embedded resource is used.");
        }

        EnsureMetadataLoaded();
    }

    public TableMetadata? GetTableMetadata(string tableName)
    {
        if (_cachedMetadata == null) return null;
        return _cachedMetadata.Tables.TryGetValue(tableName, out var meta) ? meta : null;
    }

    public ColumnMetadata? GetColumnMetadata(string tableName, string columnName)
    {
        var table = GetTableMetadata(tableName);
        if (table == null) return null;

        // Exact match first
        if (table.Columns.TryGetValue(columnName, out var exact))
            return exact;

        // Allow simple prefix wildcard patterns (e.g., RowNumber-*)
        foreach (var kvp in table.Columns)
        {
            if (kvp.Key.EndsWith("*", StringComparison.OrdinalIgnoreCase))
            {
                var prefix = kvp.Key[..^1];
                if (columnName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    return kvp.Value;
            }
        }

        return null;
    }

    public ReportMetadata? GetReportMetadata(string? reportName)
    {
        if (string.IsNullOrWhiteSpace(reportName) || _cachedMetadata == null)
            return null;

        return _cachedMetadata.Reports.TryGetValue(reportName, out var meta) ? meta : null;
    }

    public ReportPageMetadata? GetReportPage(string? reportName, string pageName)
    {
        var report = GetReportMetadata(reportName);
        if (report == null) return null;

        return report.Pages.TryGetValue(pageName, out var pageMeta) ? pageMeta : null;
    }

    public DescriptionCoverage CalculateDescriptionCoverage(IEnumerable<TableAnalysis> tables)
    {
        var coverage = new DescriptionCoverage();
        foreach (var table in tables)
        {
            coverage.TotalTables++;
            var hasTableDescription = DescriptionQuality.IsMeaningful(table.Description);
            if (hasTableDescription) coverage.DescribedTables++;
            else coverage.TablesMissingDescriptions.Add(table.TableName);

            foreach (var column in table.ColumnDetails)
            {
                coverage.TotalColumns++;
                if (DescriptionQuality.IsMeaningful(column.BusinessMeaning))
                {
                    coverage.DescribedColumns++;
                }
                else
                {
                    coverage.ColumnsMissingDescriptions.Add($"{table.TableName}.{column.Name}");
                }
            }
        }

        return coverage;
    }

    public ReportCompleteness CalculateReportCompleteness(bool hasToonSlice, int? pageCount = null, int? visualCount = null, bool hasMetadata = false)
    {
        var missing = new List<string>();
        double score = 0;

        // Toon slice is now the primary source for report analysis
        if (hasToonSlice) score += 60;
        else missing.Add("toonReport slice");

        if (hasMetadata) score += 30;
        else missing.Add("report metadata");

        if (pageCount.HasValue && pageCount.Value > 0)
        {
            score += 5; // retain small contribution for structural counts
        }
        else
        {
            missing.Add("page count");
        }

        if (visualCount.HasValue && visualCount.Value > 0)
        {
            score += 5;
        }
        else
        {
            missing.Add("visual count");
        }

        return new ReportCompleteness
        {
            HasToonSlice = hasToonSlice,
            PageCount = pageCount,
            VisualCount = visualCount,
            HasMetadata = hasMetadata,
            Score = Math.Min(100, score),
            Missing = missing
        };
    }

    private void EnsureMetadataLoaded()
    {
        lock (CacheLock)
        {
            if (_cachedMetadata != null)
                return;

            try
            {
                _cachedMetadata = EmbeddedJson.DeserializeRequired<BusinessMetadata>(
                    EmbeddedResourceName,
                    new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true,
                        ReadCommentHandling = JsonCommentHandling.Skip
                    });

                _cachedError = null;
                _logger?.LogInformation("Business semantics dictionary loaded from embedded resource {Resource}", EmbeddedResourceName);
            }
            catch (Exception ex)
            {
                _cachedError = $"Failed to load business semantics dictionary: {ex.Message}";
                _logger?.LogError(ex, _cachedError);
                throw;
            }
        }
    }
}

public static class DescriptionQuality
{
    private static readonly string[] GenericPatterns =
    {
        "Business data field",
        "Unique identifier",
        "Timestamp or date value",
        "Current status or state",
        "Numeric count or quantity",
        "Descriptive name or title",
        "*No description*",
        "No description"
    };

    public static bool IsMeaningful(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
            return false;

        if (description.Length < 20)
            return false;

        return !GenericPatterns.Any(pattern =>
            description.Equals(pattern, StringComparison.OrdinalIgnoreCase));
    }
}
