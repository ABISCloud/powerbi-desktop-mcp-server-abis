using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Documentation.Metadata;
using PbiMcpServer.Services.Analysis;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Analyzes tables in the model
/// Extracted from MarkdownDocumentationGenerator.cs lines 919-961
/// </summary>
public class TableAnalyzer : ITableAnalyzer
{
    private readonly ILogger<TableAnalyzer>? _logger;
    private readonly IBusinessMetadataProvider _metadataProvider;
    private readonly ITableClassificationService? _classificationService;

    public TableAnalyzer(
        IBusinessMetadataProvider? metadataProvider = null, 
        ILogger<TableAnalyzer>? logger = null,
        ITableClassificationService? classificationService = null)
    {
        _metadataProvider = metadataProvider ?? new BusinessMetadataProvider();
        _logger = logger;
        _classificationService = classificationService;
    }

    public Task<List<TableAnalysis>> AnalyzeTablesAsync(
        Model model,
        CancellationToken cancellationToken = default)
    {
        var result = AnalyzeTablesCore(model);
        return Task.FromResult(result);
    }

    private List<TableAnalysis> AnalyzeTablesCore(Model model)
    {
        var tables = model.Tables.Cast<Table>().ToList();
        _logger?.LogInformation("Analyzing {TableCount} tables from model", tables.Count);
        
        var results = new List<TableAnalysis>();
        var descriptionEnricher = new DescriptionEnricher(null, _metadataProvider); // Logger not available for DescriptionEnricher

        foreach (var table in tables)
        {
            _logger?.LogDebug("Analyzing table: {TableName} ({ColumnCount} columns)", table.Name, table.Columns.Count);
            var tableMetadata = _metadataProvider.GetTableMetadata(table.Name);

            var analysis = new TableAnalysis
            {
                TableName = table.Name,
                Domain = DetermineTableDomain(table),
                Type = DetermineTableType(table),
                StorageMode = DetermineStorageMode(table),
                ColumnCount = table.Columns.Count,
                Description = !string.IsNullOrWhiteSpace(tableMetadata?.Description)
                    ? tableMetadata!.Description
                    : table.Description
            };

            // Extract column details with enriched descriptions
            foreach (var column in table.Columns.Cast<Column>())
            {
                var columnMetadata = _metadataProvider.GetColumnMetadata(table.Name, column.Name);
                var columnDetail = new TableColumnDetail
                {
                    Name = column.Name,
                    DataType = column.DataType.ToString(),
                    Format = column.FormatString ?? string.Empty,
                    ElementType = IsKeyColumn(column, table) ? "Key Column" : "Column",
                    Scope = columnMetadata?.Scope ?? InferScope(column.Name),
                    UsedBy = columnMetadata?.UsedBy ?? InferUsedBy(column.Name)
                };
                
                // Use metadata-provided description first, then TOM description, then inference
                if (!string.IsNullOrWhiteSpace(columnMetadata?.BusinessMeaning))
                {
                    columnDetail.BusinessMeaning = columnMetadata.BusinessMeaning!;
                }
                else if (!string.IsNullOrWhiteSpace(column.Description))
                {
                    columnDetail.BusinessMeaning = column.Description;
                }
                else
                {
                    // Infer initial meaning - will be enriched later with process flow context
                    var inferredMeaning = InferMeaning(column.Name);
                    columnDetail.BusinessMeaning = inferredMeaning;
                    
                    // If inference is generic, mark for enrichment
                    if (inferredMeaning.Equals("Business data field", StringComparison.OrdinalIgnoreCase) ||
                        inferredMeaning.Equals("Unique identifier", StringComparison.OrdinalIgnoreCase) ||
                        inferredMeaning.Equals("Timestamp or date value", StringComparison.OrdinalIgnoreCase))
                    {
                        // Will be enriched in EnrichWithProcessFlow
                    }
                }
                
                columnDetail.DecisionImpact = columnMetadata?.DecisionImpact ?? InferImpact(column, table);
                
                analysis.ColumnDetails.Add(columnDetail);
            }

            // Identify missing elements
            analysis.MissingElements = IdentifyMissingElements(table);
            if (tableMetadata?.MissingElements?.Any() == true)
            {
                foreach (var missing in tableMetadata.MissingElements)
                {
                    if (analysis.MissingElements.All(m => !m.Name.Equals(missing.Name, StringComparison.OrdinalIgnoreCase)))
                    {
                        analysis.MissingElements.Add(new MissingElement
                        {
                            ElementType = missing.ElementType,
                            Name = missing.Name,
                            WhyNeeded = missing.WhyNeeded,
                            DecisionImpact = missing.DecisionImpact ?? string.Empty
                        });
                    }
                }
            }
            
            if (analysis.MissingElements.Any())
            {
                _logger?.LogDebug("Table {TableName} has {MissingCount} missing elements: {Missing}",
                    table.Name, analysis.MissingElements.Count, string.Join(", ", analysis.MissingElements));
            }

            results.Add(analysis);
        }
        
        _logger?.LogInformation("Table analysis complete: {TableCount} tables analyzed, {TotalColumns} total columns",
            results.Count, results.Sum(t => t.ColumnCount));

        return results;
    }

    /// <summary>
    /// Enriches table analysis with business process context
    /// </summary>
    public void EnrichWithProcessFlow(List<TableAnalysis> tables, ProcessFlow? processFlow)
    {
        if (processFlow == null)
        {
            _logger?.LogWarning("Process flow is null - skipping enrichment");
            return;
        }
        
        _logger?.LogInformation("Enriching {TableCount} tables with process flow context: {ProcessName}",
            tables.Count, processFlow.ProcessName);
        
        // Create logger adapter for DescriptionEnricher
        ILogger<DescriptionEnricher>? descriptionEnricherLogger = null;
        if (_logger is FileLoggerExtensionsLogger<TableAnalyzer> adapter)
        {
            var fileLogger = adapter.GetFileLogger();
            if (fileLogger != null)
            {
                descriptionEnricherLogger = new FileLoggerExtensionsLogger<DescriptionEnricher>(fileLogger);
            }
        }
        var descriptionEnricher = new DescriptionEnricher(descriptionEnricherLogger);
        var enrichedCount = 0;
        
        foreach (var table in tables)
        {
            foreach (var column in table.ColumnDetails)
            {
                // Always enrich generic descriptions - check for common generic patterns
                var isGeneric = string.IsNullOrWhiteSpace(column.BusinessMeaning) || 
                    column.BusinessMeaning.Equals("Business data field", StringComparison.OrdinalIgnoreCase) ||
                    column.BusinessMeaning.Equals("Unique identifier", StringComparison.OrdinalIgnoreCase) ||
                    column.BusinessMeaning.Equals("Timestamp or date value", StringComparison.OrdinalIgnoreCase) ||
                    column.BusinessMeaning.Equals("Current status or state", StringComparison.OrdinalIgnoreCase) ||
                    column.BusinessMeaning.Equals("Numeric count or quantity", StringComparison.OrdinalIgnoreCase) ||
                    column.BusinessMeaning.Equals("Descriptive name or title", StringComparison.OrdinalIgnoreCase) ||
                    column.BusinessMeaning.Length < 20; // Short descriptions likely need enrichment
                
                if (isGeneric)
                {
                    var oldMeaning = column.BusinessMeaning;
                    column.BusinessMeaning = descriptionEnricher.EnrichColumnDescription(column, table, processFlow);
                    column.DecisionImpact = descriptionEnricher.EnrichDecisionImpact(column, table, processFlow);
                    
                    if (oldMeaning != column.BusinessMeaning)
                    {
                        enrichedCount++;
                        _logger?.LogDebug("Enriched '{Table}.{Column}': '{Old}' -> '{New}'",
                            table.TableName, column.Name, oldMeaning, column.BusinessMeaning);
                    }
                }
            }
        }
        
        _logger?.LogInformation("Enrichment complete: {EnrichedCount} columns enriched with process flow context", enrichedCount);
    }

    public string DetermineTableDomain(Table table)
    {
        // Extracted from MarkdownDocumentationGenerator.cs lines 935-947
        var nameLower = table.Name.ToLowerInvariant();
        if (nameLower.Contains("qc") || nameLower.Contains("quality") || nameLower.Contains("test"))
            return "QC";
        if (nameLower.Contains("qa") || nameLower.Contains("audit") || nameLower.Contains("compliance"))
            return "QA";
        if (nameLower.Contains("integration") || nameLower.Contains("interface") || nameLower.Contains("sync"))
            return "Integration";
        if (nameLower.Contains("finance") || nameLower.Contains("cost") || nameLower.Contains("revenue"))
            return "Finance";
        return "Operations";
    }

    public string DetermineTableType(Table table)
    {
        // Use smart classification service if available
        if (_classificationService != null && table.Model != null)
        {
            var relationships = table.Model.Relationships
                .Cast<Relationship>()
                .OfType<SingleColumnRelationship>()
                .ToList();
            
            return _classificationService.GetTableTypeString(table, relationships);
        }
        
        // Fallback to legacy logic if classification service not available
        return DetermineTableTypeLegacy(table);
    }

    /// <summary>
    /// Legacy table type determination (fallback when classification service not available)
    /// </summary>
    private string DetermineTableTypeLegacy(Table table)
    {
        var nameLower = table.Name.ToLowerInvariant();
        
        // Check for date tables first
        if (nameLower.Contains("date") || nameLower.Contains("localdate"))
            return "Date";
        
        // Check for calculated tables (any partition using a DAX expression)
        if (table.Partitions.Count > 0)
        {
            var partitions = table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>().ToList();
            if (partitions.Any(p => p.SourceType == PartitionSourceType.Calculated ||
                                    p.Source is CalculatedPartitionSource))
            {
                return "Calculated (DAX)";
            }
        }
        
        // Enhanced name pattern matching (moved before generic patterns)
        // Dimension patterns - check prefix patterns first
        if (nameLower.StartsWith("ref_") || nameLower.StartsWith("dim_") || 
            nameLower.StartsWith("lookup_") || nameLower.StartsWith("master_") ||
            nameLower.StartsWith("reference_"))
            return "Dimension";
            
        // Archive patterns
        if (nameLower.EndsWith("_old") || nameLower.EndsWith("_archive") || 
            nameLower.EndsWith("_backup") || nameLower.EndsWith("_deprecated"))
            return "Archive";
        
        // Configuration/System patterns
        if (nameLower.StartsWith("refresh_") || nameLower.StartsWith("config_") ||
            nameLower.StartsWith("settings_") || nameLower.StartsWith("metadata_"))
            return "Configuration";
        
        // Staging/Raw patterns
        if (nameLower.StartsWith("stg_") || nameLower.StartsWith("staging_") ||
            nameLower.StartsWith("raw_") || nameLower.StartsWith("src_"))
            return "Staging/Raw";
        
        // Bridge patterns
        if (nameLower.StartsWith("bridge_") || nameLower.StartsWith("link_") ||
            nameLower.StartsWith("junction_") || nameLower.StartsWith("xref_"))
            return "Bridge";
        
        // Fact patterns
        if (nameLower.StartsWith("fact") || nameLower.StartsWith("fact_") || nameLower.StartsWith("fct_") ||
            nameLower.StartsWith("txn_") || nameLower.StartsWith("transaction_"))
            return "Fact";
        
        // Parameter patterns
        if (nameLower.EndsWith("_parameter") || nameLower.EndsWith("_param") ||
            nameLower.Contains("whatif"))
            return "Parameter";
        
        // Original generic patterns (lower priority)
        if (nameLower.Contains("trend") || nameLower.Contains("current") || nameLower.Contains("month"))
            return "Trending";
        if (nameLower.Contains("audit") || nameLower.Contains("log") || nameLower.Contains("history"))
            return "Audit";
        if (nameLower.Contains("process") || nameLower.Contains("workflow") || nameLower.Contains("approval"))
            return "Process";
        if (nameLower.Contains("dim") || nameLower.Contains("lookup") || nameLower.Contains("reference"))
            return "Dimension";
        
        // Default: Unknown instead of assuming Fact
        return "Unknown";
    }

    public string DetermineStorageMode(Table table)
    {
        // Extracted from MarkdownDocumentationGenerator.cs lines 919-933
        if (table.Partitions.Count == 0)
            return "Unknown";

        var modes = table.Partitions
            .Cast<Microsoft.AnalysisServices.Tabular.Partition>()
            .Select(p => p.Mode)
            .Distinct()
            .ToList();

        if (modes.Count == 1)
            return modes.First().ToString();

        if (modes.Contains(ModeType.DirectQuery) && modes.Contains(ModeType.Import))
            return "Hybrid";

        return modes.FirstOrDefault().ToString();
    }

    private bool IsKeyColumn(Column column, Table table)
    {
        // Check if column is marked as a key column
        if (column.IsKey)
            return true;
        
        // Check if column is part of any relationship (likely a key)
        var relationships = table.Model.Relationships.Cast<SingleColumnRelationship>();
        return relationships.Any(r => 
            (r.FromColumn == column || r.ToColumn == column));
    }

    private string InferScope(string columnName)
    {
        var nameLower = columnName.ToLowerInvariant();
        if (nameLower.Contains("lot") || nameLower.Contains("batch"))
            return "Lot";
        if (nameLower.Contains("sample"))
            return "Sample";
        if (nameLower.Contains("test") || nameLower.Contains("assay"))
            return "Test";
        return "General";
    }

    private string InferMeaning(string columnName)
    {
        // Concise inference based on column name patterns
        var nameLower = columnName.ToLowerInvariant();
        if (nameLower.Contains("id") || nameLower.Contains("key"))
            return "ID";
        if (nameLower.Contains("date") || nameLower.Contains("time"))
            return "Date";
        if (nameLower.Contains("status") || nameLower.Contains("state"))
            return "Status";
        if (nameLower.Contains("count") || nameLower.Contains("quantity"))
            return "Count";
        if (nameLower.Contains("name") || nameLower.Contains("title"))
            return "Name";
        return "Data";
    }

    private string InferImpact(Column column, Table table)
    {
        var nameLower = column.Name.ToLowerInvariant();
        if (IsKeyColumn(column, table))
            return "Joins";
        if (nameLower.Contains("status") || nameLower.Contains("state"))
            return "Filtering";
        if (nameLower.Contains("date") || nameLower.Contains("time"))
            return "Time analysis";
        if (nameLower.Contains("amount") || nameLower.Contains("value") || nameLower.Contains("cost"))
            return "Metrics";
        return "Analysis";
    }

    private string InferUsedBy(string columnName)
    {
        var nameLower = columnName.ToLowerInvariant();
        if (nameLower.Contains("executive") || nameLower.Contains("summary") || nameLower.Contains("kpi"))
            return "Executive";
        if (nameLower.Contains("detail") || nameLower.Contains("raw") || nameLower.Contains("technical"))
            return "Analyst";
        return "All";
    }

    private List<MissingElement> IdentifyMissingElements(Table table)
    {
        var missing = new List<MissingElement>();

        // Check if table has measures
        if (table.Measures.Count == 0)
        {
            missing.Add(new MissingElement
            {
                ElementType = "Measure",
                Name = $"Total {table.Name} Count",
                WhyNeeded = "Basic volume tracking for executive reporting",
                DecisionImpact = "Enables high-level volume metrics for decision-making"
            });
        }

        // Check for common missing measures based on table type
        var tableType = DetermineTableType(table);
        if (tableType == "Fact" && !table.Measures.Cast<Measure>().Any(m => m.Name.Contains("Total", StringComparison.OrdinalIgnoreCase)))
        {
            missing.Add(new MissingElement
            {
                ElementType = "Measure",
                Name = $"Total {table.Name} Records",
                WhyNeeded = "Standard fact table aggregation",
                DecisionImpact = "Provides baseline metrics for analysis"
            });
        }

        return missing;
    }
}
