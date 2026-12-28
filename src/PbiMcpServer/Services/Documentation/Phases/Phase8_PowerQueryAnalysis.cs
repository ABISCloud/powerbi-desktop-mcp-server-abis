using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Models.BestPractices;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 8: Power Query Analysis
/// Extracts Power Query M code and detects issues
/// This MUST run before Phase 9 (Document Generation) so M code is available for markdown
/// </summary>
public class Phase8_PowerQueryAnalysis : IAnalysisPhase
{
    private readonly ILogger<Phase8_PowerQueryAnalysis>? _logger;
    private readonly PowerQuerySourceScanner _powerQuerySourceScanner;
    private readonly ITableTypeDetector _tableTypeDetector;
    private readonly IMCodeContextAnalyzer _mCodeContextAnalyzer;

    public string PhaseName => "Power Query & Usage Reality";
    public int PhaseNumber => 5;

    public Phase8_PowerQueryAnalysis(
        PowerQuerySourceScanner powerQuerySourceScanner,
        ITableTypeDetector tableTypeDetector,
        IMCodeContextAnalyzer mCodeContextAnalyzer,
        ILogger<Phase8_PowerQueryAnalysis>? logger = null)
    {
        _powerQuerySourceScanner = powerQuerySourceScanner ?? throw new ArgumentNullException(nameof(powerQuerySourceScanner));
        _tableTypeDetector = tableTypeDetector ?? throw new ArgumentNullException(nameof(tableTypeDetector));
        _mCodeContextAnalyzer = mCodeContextAnalyzer ?? throw new ArgumentNullException(nameof(mCodeContextAnalyzer));
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(
        AnalysisContext context,
        CancellationToken cancellationToken = default)
    {
        var result = await ExecuteCoreAsync(context, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<PhaseResult> ExecuteCoreAsync(AnalysisContext context, CancellationToken cancellationToken)
    {
        var result = new PhaseResult
        {
            PhaseName = PhaseName,
            PhaseNumber = PhaseNumber
        };

        try
        {
            _logger?.LogInformation("Phase 8: Power Query Analysis started");

            var model = context.Model;
            var tables = new List<TableMCode>();
            var processedTableNames = new HashSet<string>();

            _logger?.LogInformation("Phase 8: Analyzing {TableCount} tables for Power Query M code", model.Tables.Count);

            foreach (var table in model.Tables.Cast<Table>())
            {
                processedTableNames.Add(table.Name);
                
                if (table.Partitions.Count == 0)
                {
                    _logger?.LogWarning("Table '{TableName}' has no partitions - skipping M code extraction", table.Name);
                    tables.Add(new TableMCode
                    {
                        TableName = table.Name,
                        StorageMode = "Unknown",
                        Availability = AnalysisAvailability.NotAvailable("Table has no partitions. Power Query M expression is not available."),
                        Issues = new List<MCodeIssue> { new MCodeIssue { Severity = "Low", Issue = "Table has no partitions" } }
                    });
                    continue;
                }

                var partition = table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>().FirstOrDefault();
                if (partition == null)
                {
                    _logger?.LogWarning("Table '{TableName}' has partitions but first partition is null", table.Name);
                    continue;
                }

                if (partition.Source is MPartitionSource mSource)
                {
                    var mCode = mSource.Expression ?? string.Empty;
                    var storageMode = partition.Mode.ToString();
                    var detection = _tableTypeDetector.Detect(table.Name, mCode);
                    var issues = await _mCodeContextAnalyzer.AnalyzeAsync(
                        table.Name,
                        mCode,
                        detection,
                        cancellationToken).ConfigureAwait(false);

                    if (string.IsNullOrWhiteSpace(mCode))
                    {
                        _logger?.LogWarning("Table '{TableName}' has MPartitionSource but Expression is empty", table.Name);
                        issues = issues.Concat(new[] { new MCodeIssue { Severity = "Medium", Issue = "M code expression is empty" } }).ToList();
                    }

                    tables.Add(new TableMCode
                    {
                        TableName = table.Name,
                        MCode = string.IsNullOrWhiteSpace(mCode) ? string.Empty : mCode,
                        StorageMode = storageMode,
                        Availability = string.IsNullOrWhiteSpace(mCode)
                            ? AnalysisAvailability.NotAvailable("Power Query M partition source exists but the M expression is empty.")
                            : AnalysisAvailability.Available(),
                        Issues = issues.ToList()
                    });
                    
                    _logger?.LogDebug("Extracted M code for '{TableName}': {CodeLength} characters, {IssueCount} issues",
                        table.Name, mCode.Length, issues.Count());
                }
                else if (partition.Source is CalculatedPartitionSource calcSource)
                {
                    // Calculated tables use DAX, not M
                    var daxExpression = calcSource.Expression ?? string.Empty;
                    tables.Add(new TableMCode
                    {
                        TableName = table.Name,
                        StorageMode = partition.Mode.ToString(),
                        Availability = AnalysisAvailability.NotAvailable("Calculated table uses DAX. Power Query M expression is not available."),
                        Issues = new List<MCodeIssue>()
                    });
                    
                    _logger?.LogDebug("Table '{TableName}' is a calculated table (DAX), not M code", table.Name);
                }
                else if (partition.Source is QueryPartitionSource querySource)
                {
                    // DirectQuery tables - no M code available
                    tables.Add(new TableMCode
                    {
                        TableName = table.Name,
                        StorageMode = partition.Mode.ToString(),
                        Availability = AnalysisAvailability.NotAvailable("DirectQuery partition source detected. Power Query M expression is not available."),
                        Issues = new List<MCodeIssue>()
                    });
                    
                    _logger?.LogDebug("Table '{TableName}' is DirectQuery - no M code to extract", table.Name);
                }
                else
                {
                    // Unknown partition source type
                    var sourceType = partition.Source?.GetType().Name ?? "Unknown";
                    tables.Add(new TableMCode
                    {
                        TableName = table.Name,
                        StorageMode = partition.Mode.ToString(),
                        Availability = AnalysisAvailability.NotAvailable($"Partition source type '{sourceType}' is not supported for M extraction."),
                        Issues = new List<MCodeIssue> { new MCodeIssue { Severity = "Low", Issue = $"Unsupported partition source type: {sourceType}" } }
                    });
                    
                    _logger?.LogWarning("Table '{TableName}' has unsupported partition source type: {SourceType}", table.Name, sourceType);
                }
            }

            _logger?.LogInformation("Phase 8: Processed {ProcessedCount}/{TotalCount} tables. Tables with M code: {MCodeCount}",
                processedTableNames.Count, model.Tables.Count, tables.Count(t => !string.IsNullOrWhiteSpace(t.MCode) && !t.MCode.StartsWith("//")));

            context.SetData("powerQueryTables", tables);

            // Extract data sources for downstream domain detection and documentation
            var metadata = new ModelMetadata
            {
                Name = context.Request?.ModelName ?? string.Empty,
                Tables = tables.Select(t => new TableMetadata
                {
                    Name = t.TableName,
                    Partitions = new List<PartitionMetadata>
                    {
                        new() { Name = t.TableName, MExpression = t.MCode }
                    }
                }).ToList()
            };

            var dataSources = _powerQuerySourceScanner.Extract(metadata);
            context.SetData("dataSources", dataSources);

            _logger?.LogInformation(
                "Phase 8 complete: {TableCount} tables with M code analyzed",
                tables.Count);

            result.Success = true;
            result.Data = new { TableCount = tables.Count };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Phase 8 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return result;
    }

}
