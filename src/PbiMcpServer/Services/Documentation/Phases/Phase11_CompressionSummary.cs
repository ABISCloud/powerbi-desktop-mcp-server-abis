using System.Text.Json;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Services.Analysis;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 11: Compression Summary
/// Produces a lean VertiPaq storage summary for Section 15.0 of the autodoc.
/// </summary>
public class Phase11_CompressionSummary : IAnalysisPhase
{
    private readonly DmvQueryService _dmvQueryService;
    private readonly ILogger<Phase11_CompressionSummary>? _logger;

    public string PhaseName => "Compression Summary";
    public int PhaseNumber => 11;

    public Phase11_CompressionSummary(
        DmvQueryService dmvQueryService,
        ILogger<Phase11_CompressionSummary>? logger = null)
    {
        _dmvQueryService = dmvQueryService ?? throw new ArgumentNullException(nameof(dmvQueryService));
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(
        AnalysisContext context,
        CancellationToken cancellationToken = default)
    {
        // #region agent log - Phase 11 entry
        // #endregion

        var result = new PhaseResult
        {
            PhaseName = PhaseName,
            PhaseNumber = PhaseNumber
        };

        try
        {
            _logger?.LogInformation("Phase 11: Compression Summary started");

            // #region agent log - Before DMV call
            // #endregion

            // Hard prerequisite: connected model (DMV service will fail fast otherwise)
            var modelSummary = await _dmvQueryService.GetModelSummaryAsync(cancellationToken);

            var topTables = modelSummary.Tables
                .OrderByDescending(t => t.UsedSize)
                .ToList();

            var columnsByTable = modelSummary.Columns
                .GroupBy(c => c.TableName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

            var tableSummaries = new List<CompressionTableSummary>();
            foreach (var table in topTables)
            {
                columnsByTable.TryGetValue(table.TableName, out var columns);
                var largestColumn = columns?
                    .OrderByDescending(c => c.DictionarySize)
                    .FirstOrDefault();

                tableSummaries.Add(new CompressionTableSummary
                {
                    TableName = table.TableName,
                    RowCount = table.RowCount,
                    SizeMb = Math.Round(table.SizeMb, 2),
                    SizeKb = Math.Round(table.SizeMb * 1024.0, 2),
                    DictSizeMb = Math.Round(table.DictionarySize / (1024.0 * 1024.0), 2),
                    ColumnCount = columns?.Count ?? 0,
                    LargestColumn = largestColumn?.ColumnName ?? "-",
                    LargestColumnSizeKb = largestColumn != null
                        ? Math.Round(largestColumn.DictionarySizeKb, 2)
                        : 0
                });
            }

            var summary = new CompressionSummaryResult
            {
                TotalTables = modelSummary.TotalTables,
                TotalColumns = modelSummary.TotalColumns,
                TotalRows = modelSummary.TotalRows,
                TotalSizeMb = Math.Round(modelSummary.TotalSizeMb, 2),
                TotalSizeKb = Math.Round(modelSummary.TotalSizeMb * 1024.0, 2),
                Tables = tableSummaries
            };

            context.SetData("compressionSummary", summary);

            // #region agent log - Phase 11 success
            // #endregion

            result.Success = true;
            result.Data = summary;

            _logger?.LogInformation(
                "Phase 11 complete: {TableCount} tables, {SizeMb:F2} MB total",
                summary.TotalTables,
                summary.TotalSizeMb);
        }
        catch (Exception ex)
        {
            // #region agent log - Phase 11 error
            // #endregion

            _logger?.LogError(ex, "Phase 11 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }

    public class CompressionSummaryResult
    {
        public int TotalTables { get; set; }
        public int TotalColumns { get; set; }
        public long TotalRows { get; set; }
        public double TotalSizeMb { get; set; }
        public double TotalSizeKb { get; set; }
        public List<CompressionTableSummary> Tables { get; set; } = new();
    }

    public class CompressionTableSummary
    {
        public string TableName { get; set; } = string.Empty;
        public long RowCount { get; set; }
        public double SizeMb { get; set; }
        public double SizeKb { get; set; }
        public double DictSizeMb { get; set; }
        public int ColumnCount { get; set; }
        public string LargestColumn { get; set; } = string.Empty;
        public double LargestColumnSizeKb { get; set; }
    }
}





