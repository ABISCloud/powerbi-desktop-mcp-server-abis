using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.AnalysisServices.Tabular;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.ReportAnalysis;
using PbiMcpServer.Services.Documentation.Analyzers;
using PbiMcpServer.Services.Documentation.Metadata;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Service for generating enhanced table descriptions with business value, report usage,
/// usage patterns, and informative scoring
/// </summary>
public interface IDescriptionEnhancementService
{
    /// <summary>
    /// Generates enhanced description for a specific table
    /// </summary>
    Task<EnhancedTableDescription> GenerateEnhancedDescriptionAsync(
        string tableName,
        Model model,
        ReportUsageResult? reportUsage = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Generates enhanced descriptions for multiple tables, including their columns and measures
    /// </summary>
    Task<EnhancedDescriptionResult> GenerateEnhancedDescriptionsAsync(
        IEnumerable<string> tableNames,
        Model model,
        ReportUsageResult? reportUsage = null,
        Dictionary<string, JsonNode>? contextData = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Calculates informative score (0-100) based on usage patterns and impact
    /// </summary>
    int CalculateInformativeScore(TableAnalysis tableAnalysis, ReportUsage? reportUsage);

    /// <summary>
    /// Updates the generated descriptions in the AnalysisContext with enhanced information
    /// </summary>
    Task UpdateDescriptionsInContextAsync(
        string workspaceId,
        string? graphId,
        EnhancedDescriptionResult enhancedResult,
        Model model,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Combined result of enhanced description generation
/// </summary>
public class EnhancedDescriptionResult
{
    public List<EnhancedTableDescription> Tables { get; set; } = new();
    public List<GeneratedDescription> Columns { get; set; } = new();
    public List<GeneratedDescription> Measures { get; set; } = new();
    public double ManualEffortHours { get; set; }
}

/// <summary>
/// Enhanced table description with business value, usage patterns, and scoring
/// </summary>
public class EnhancedTableDescription
{
    public string TableName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public int InformativeScore { get; set; }
    public BusinessValue BusinessValue { get; set; } = new();
    public ReportUsage ReportUsage { get; set; } = new();
    public UsagePatterns UsagePatterns { get; set; } = new();
    public TechnicalDetails TechnicalDetails { get; set; } = new();
    public string Reasoning { get; set; } = string.Empty;
}

/// <summary>
/// Business value assessment
/// </summary>
public class BusinessValue
{
    public string Summary { get; set; } = string.Empty;
    public List<string> UserRoles { get; set; } = new();
    public List<string> UseCases { get; set; } = new();
    public string ComplianceContext { get; set; } = string.Empty;
}

/// <summary>
/// Report usage analysis
/// </summary>
public class ReportUsage
{
    public int TotalVisuals { get; set; }
    public int ReportCount { get; set; }
    public List<ReportDetail> Reports { get; set; } = new();
    public bool IsActivelyUsed { get; set; }
}

/// <summary>
/// Individual report usage detail
/// </summary>
public class ReportDetail
{
    public string ReportName { get; set; } = string.Empty;
    public string ComplianceLevel { get; set; } = string.Empty; // GxP, Non-GxP, etc.
    public int VisualCount { get; set; }
    public int PageCount { get; set; }
}

/// <summary>
/// Usage patterns analysis
/// </summary>
public class UsagePatterns
{
    public Dictionary<string, int> VisualTypes { get; set; } = new();
    public int SlicerUsage { get; set; }
    public int KpiUsage { get; set; }
    public int TrendChartUsage { get; set; }
    public int DetailTableUsage { get; set; }
    public int PageCount { get; set; }
    public List<string> CommonPatterns { get; set; } = new();
}

/// <summary>
/// Technical details
/// </summary>
public class TechnicalDetails
{
    public string TableType { get; set; } = string.Empty;
    public string StorageMode { get; set; } = string.Empty;
    public int ColumnCount { get; set; }
    public int MeasureCount { get; set; }
    public string Domain { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

/// <summary>
/// Implementation of enhanced description generation
/// </summary>
public class DescriptionEnhancementService : IDescriptionEnhancementService
{
    private readonly ITableAnalyzer _tableAnalyzer;
    private readonly IBusinessMetadataProvider _metadataProvider;
    private readonly AnalysisContextPersistence _contextPersistence;
    private readonly DescriptionsPersistence _descriptionsPersistence;
    private readonly IDescriptionGenerationService _descriptionGenerator;
    private readonly ILogger<DescriptionEnhancementService>? _logger;

    // Enrichment components
    private readonly InformativeScoreCalculator _scoreCalculator;
    private readonly BusinessContextExtractor _businessExtractor;
    private readonly UsageContextExtractor _usageExtractor;
    private readonly LineageContextExtractor _lineageExtractor;
    private readonly DescriptionComposer _composer;
    private readonly QualityContextExtractor _qualityExtractor;

    public DescriptionEnhancementService(
        ITableAnalyzer tableAnalyzer,
        IBusinessMetadataProvider? metadataProvider = null,
        AnalysisContextPersistence? contextPersistence = null,
        DescriptionsPersistence? descriptionsPersistence = null,
        IDescriptionGenerationService? descriptionGenerator = null,
        ILogger<DescriptionEnhancementService>? logger = null)
    {
        _tableAnalyzer = tableAnalyzer ?? new TableAnalyzer(metadataProvider);
        _metadataProvider = metadataProvider ?? new BusinessMetadataProvider();
        _contextPersistence = contextPersistence ?? throw new ArgumentNullException(nameof(contextPersistence));
        _descriptionsPersistence = descriptionsPersistence ?? throw new ArgumentNullException(nameof(descriptionsPersistence));
        _descriptionGenerator = descriptionGenerator ?? new DescriptionGenerationService(null);
        _logger = logger;

        // Initialize enrichment components
        _scoreCalculator = new InformativeScoreCalculator();
        _businessExtractor = new BusinessContextExtractor();
        _usageExtractor = new UsageContextExtractor();
        _lineageExtractor = new LineageContextExtractor();
        _composer = new DescriptionComposer();
        _qualityExtractor = new QualityContextExtractor();
    }

    public async Task<EnhancedTableDescription> GenerateEnhancedDescriptionAsync(
        string tableName,
        Model model,
        ReportUsageResult? reportUsage = null,
        CancellationToken cancellationToken = default)
    {
        var result = await GenerateEnhancedDescriptionsAsync(
            new[] { tableName }, model, reportUsage, null, cancellationToken);

        return result.Tables.FirstOrDefault() ?? new EnhancedTableDescription { TableName = tableName };
    }

    public async Task<EnhancedDescriptionResult> GenerateEnhancedDescriptionsAsync(
        IEnumerable<string> tableNames,
        Model model,
        ReportUsageResult? reportUsageResult = null,
        Dictionary<string, JsonNode>? contextData = null,
        CancellationToken cancellationToken = default)
    {
        var tableNamesList = tableNames.ToList();
        _logger?.LogInformation("Generating enhanced descriptions for {Count} tables, including columns and measures", tableNamesList.Count);

        // Get table analyses
        var tableAnalyses = await _tableAnalyzer.AnalyzeTablesAsync(model, cancellationToken);
        var relevantAnalyses = tableAnalyses
            .Where(ta => tableNamesList.Contains(ta.TableName, StringComparer.OrdinalIgnoreCase))
            .ToList();

        var result = new EnhancedDescriptionResult();

        // Rich context from ABIS files (when provided)
        JsonNode? analysisContext = null;
        JsonNode? codeQualityContext = null;
        JsonNode? unusedAnalysisContext = null;
        JsonNode? graphLineageSlice = null;

        if (contextData != null)
        {
            contextData.TryGetValue("AbisAutodoc_AnalysisContext.json", out analysisContext);
            contextData.TryGetValue("AbisAutodoc_CodeQuality.json", out codeQualityContext);
            contextData.TryGetValue("AbisAutodoc_UnusedAnalysis.json", out unusedAnalysisContext);
            contextData.TryGetValue("graphLineageSlice.json", out graphLineageSlice);
        }

        foreach (var tableName in tableNamesList)
        {
            var analysis = relevantAnalyses.FirstOrDefault(
                ta => ta.TableName.Equals(tableName, StringComparison.OrdinalIgnoreCase));

            if (analysis == null)
            {
                _logger?.LogWarning("Table analysis not found for {TableName}", tableName);
                continue;
            }

            // 1) Generate table rich description
            var enhancedTable = GenerateSingleEnhancedDescription(
                analysis, model, reportUsageResult, analysisContext, codeQualityContext, unusedAnalysisContext, graphLineageSlice);
            result.Tables.Add(enhancedTable);

            // 2) Generate enriched column descriptions
            var table = model.Tables.Find(tableName);
            if (table != null)
            {
                foreach (var column in table.Columns.Cast<Column>())
                {
                    if (column.IsHidden || column.Type == ColumnType.RowNumber) continue;

                    // Calculate informative score
                    var score = _scoreCalculator.CalculateColumnScore(tableName, column.Name, null);

                    // Extract contexts
                    var businessContext = _businessExtractor.ExtractBusinessContext(tableName, analysisContext, codeQualityContext);
                    var usageContext = _usageExtractor.ExtractColumnUsageContext(tableName, column.Name, analysisContext, unusedAnalysisContext);
                    QualityContext? qualityContext = null; // No column-level quality today

                    // Core pattern-based description as base
                    // Always use intelligent fallback if description is empty, minimal (just "."), or too short
                    var baseDesc = column.Description;
                    if (string.IsNullOrWhiteSpace(baseDesc) || 
                        baseDesc.Trim() == "." || 
                        baseDesc.Trim().Length < 10)
                    {
                        // Use intelligent fallback generator that uses available context
                        // (column name patterns, data types, relationships, table context)
                        baseDesc = GenerateIntelligentColumnDescription(column, table, model);
                    }

                    // Compose enriched description with model and table for intelligent context research
                    var enrichedDesc = _composer.ComposeColumnDescription(
                        column, tableName, score, businessContext, usageContext, qualityContext, baseDesc, model, table);

                    result.Columns.Add(new GeneratedDescription
                    {
                        TableName = tableName,
                        ColumnName = column.Name,
                        Description = enrichedDesc,
                        Confidence = score.Score >= 50 ? DescriptionConfidence.High :
                                     score.Score >= 20 ? DescriptionConfidence.Medium :
                                     DescriptionConfidence.Low,
                        Reasoning = "Enriched with agent intelligence"
                    });
                }

                // 3) Generate enriched measure descriptions
                foreach (var measure in table.Measures.Cast<Measure>())
                {
                    if (measure.IsHidden) continue;

                    // Calculate informative score
                    var score = _scoreCalculator.CalculateMeasureScore(tableName, measure.Name, null);

                    // Extract contexts
                    var businessContext = _businessExtractor.ExtractBusinessContext(tableName, analysisContext, codeQualityContext);
                    var usageContext = _usageExtractor.ExtractMeasureUsageContext(tableName, measure.Name, analysisContext, unusedAnalysisContext);
                    var lineageContext = _lineageExtractor.ExtractLineageContext(tableName, graphLineageSlice);
                    var qualityContext = _qualityExtractor.ExtractMeasureQualityContext(tableName, measure.Name, codeQualityContext);

                    // Compose enriched description
                    var enrichedDesc = _composer.ComposeMeasureDescription(
                        measure, tableName, score, businessContext, usageContext, lineageContext, qualityContext,
                        measure.Description ?? $"Calculated metric for {measure.Name}");

                    result.Measures.Add(new GeneratedDescription
                    {
                        TableName = tableName,
                        MeasureName = measure.Name,
                        Description = enrichedDesc,
                        Confidence = score.Score >= 70 ? DescriptionConfidence.High :
                                     score.Score >= 30 ? DescriptionConfidence.Medium :
                                     DescriptionConfidence.Low,
                        Reasoning = "Enriched with agent intelligence"
                    });
                }
            }
        }

        // Calculate manual effort estimate: (table + column + measure) * 0.15
        var totalElements = result.Tables.Count + result.Columns.Count + result.Measures.Count;
        result.ManualEffortHours = totalElements * 0.15;

        _logger?.LogInformation("Generated enhanced results: {Tables} tables, {Columns} columns, {Measures} measures. Estimated manual effort: {Hours:F1} hours", 
            result.Tables.Count, result.Columns.Count, result.Measures.Count, result.ManualEffortHours);
            
        return result;
    }

    private EnhancedTableDescription GenerateSingleEnhancedDescription(
        TableAnalysis tableAnalysis,
        Model model,
        ReportUsageResult? reportUsageResult,
        JsonNode? analysisContext,
        JsonNode? codeQualityContext,
        JsonNode? unusedAnalysisContext,
        JsonNode? graphLineageSlice)
    {
        var tableName = tableAnalysis.TableName;
        var table = model.Tables.Find(tableName);

        // Extract report usage for this table
        var tableReportUsage = ExtractReportUsage(tableName, reportUsageResult);

        // Calculate informative score
        var informativeScore = CalculateInformativeScore(tableAnalysis, tableReportUsage);

        // Generate title
        var title = GenerateTitle(tableAnalysis, informativeScore);

        // Build business value
        var businessValue = BuildBusinessValue(tableAnalysis, tableReportUsage);

        // Build usage patterns
        var usagePatterns = BuildUsagePatterns(tableReportUsage);

        // Build technical details
        var technicalDetails = BuildTechnicalDetails(tableAnalysis);

        // Enrich description using rich context if available
        var businessContext = _businessExtractor.ExtractBusinessContext(tableName, analysisContext, codeQualityContext);
        var usageContext = _usageExtractor.ExtractUsageContext(tableName, analysisContext, unusedAnalysisContext);
        var lineageContext = _lineageExtractor.ExtractLineageContext(tableName, graphLineageSlice);
        var qualityContext = _qualityExtractor.ExtractTableQualityContext(tableName, codeQualityContext);

        if (table != null)
        {
            var informative = new InformativeScore { Score = informativeScore, VisualCount = tableReportUsage?.TotalVisuals ?? usageContext.TotalVisuals };
            technicalDetails.Description = _composer.ComposeTableDescription(
                table,
                informative,
                businessContext,
                usageContext,
                lineageContext,
                qualityContext,
                technicalDetails.Description);
        }

        var enhanced = new EnhancedTableDescription
        {
            TableName = tableName,
            Title = title,
            InformativeScore = informativeScore,
            BusinessValue = businessValue,
            ReportUsage = tableReportUsage ?? new ReportUsage(),
            UsagePatterns = usagePatterns,
            TechnicalDetails = technicalDetails,
            Reasoning = GenerateReasoning(tableAnalysis, tableReportUsage, informativeScore)
        };

        _logger?.LogDebug("Generated enhanced description for {TableName} with score {Score}",
            tableName, informativeScore);

        return enhanced;
    }

    private ReportUsage? ExtractReportUsage(string tableName, ReportUsageResult? reportUsageResult)
    {
        if (reportUsageResult == null)
            return null;

        // Check if this table is used in any columns or measures
        var isUsedInColumns = reportUsageResult.DirectUsage?.Columns?
            .Any(c => c.Table.Equals(tableName, StringComparison.OrdinalIgnoreCase)) ?? false;

        var isUsedInMeasures = reportUsageResult.DirectUsage?.Measures?
            .Any(m => m.Table.Equals(tableName, StringComparison.OrdinalIgnoreCase)) ?? false;

        var isUsedInTables = reportUsageResult.DirectUsage?.Tables?
            .Any(t => t.Equals(tableName, StringComparison.OrdinalIgnoreCase)) ?? false;

        var isActivelyUsed = isUsedInColumns || isUsedInMeasures || isUsedInTables;

        if (!isActivelyUsed)
            return new ReportUsage { IsActivelyUsed = false };

        // Count usage details
        var columnUsageCount = reportUsageResult.DirectUsage?.Columns?
            .Count(c => c.Table.Equals(tableName, StringComparison.OrdinalIgnoreCase)) ?? 0;

        var measureUsageCount = reportUsageResult.DirectUsage?.Measures?
            .Count(m => m.Table.Equals(tableName, StringComparison.OrdinalIgnoreCase)) ?? 0;

        var totalVisuals = (columnUsageCount + measureUsageCount) * 2; // Estimate visuals per usage

        return new ReportUsage
        {
            TotalVisuals = Math.Max(totalVisuals, 1), // At least 1 if used
            ReportCount = 1, // Current implementation doesn't break down by report
            Reports = new List<ReportDetail>
            {
                new ReportDetail
                {
                    ReportName = reportUsageResult.Report,
                    ComplianceLevel = InferComplianceLevel(reportUsageResult.Report),
                    VisualCount = Math.Max(totalVisuals, 1),
                    PageCount = reportUsageResult.Pages
                }
            },
            IsActivelyUsed = true
        };
    }

    private string InferComplianceLevel(string reportName)
    {
        var name = reportName.ToLowerInvariant();
        if (name.Contains("gxp") || name.Contains("compliance") || name.Contains("audit"))
            return "GxP";
        return "Non-GxP";
    }

    public int CalculateInformativeScore(TableAnalysis tableAnalysis, ReportUsage? reportUsage)
    {
        var score = 0;

        // Base score from table type and structure (0-30 points)
        var tableType = tableAnalysis.Type?.ToLowerInvariant() ?? "";
        if (tableType.Contains("fact") || tableType.Contains("transaction"))
            score += 25; // Transactional data is highly valuable
        else if (tableType.Contains("dimension") || tableType.Contains("reference"))
            score += 20; // Reference data is important
        else if (tableType.Contains("measure") || tableType.Contains("calculated"))
            score += 15; // Calculated measures are valuable
        else
            score += 10;

        // Report usage impact (0-40 points)
        if (reportUsage != null)
        {
            var usageMultiplier = Math.Min(reportUsage.TotalVisuals / 10.0, 3.0); // Max 3x multiplier
            score += (int)(usageMultiplier * 10);

            if (reportUsage.ReportCount > 5) score += 10; // Widely used
            else if (reportUsage.ReportCount > 2) score += 5;  // Moderately used
        }

        // Column richness (0-15 points)
        var columnScore = Math.Min(tableAnalysis.ColumnCount / 5.0, 3.0) * 5;
        score += (int)columnScore;

        // Business metadata presence (0-15 points)
        var metadata = _metadataProvider.GetTableMetadata(tableAnalysis.TableName);
        if (metadata != null)
        {
            if (!string.IsNullOrWhiteSpace(metadata.Description)) score += 5;
            if (metadata.MissingElements?.Any() == false) score += 5; // Complete metadata
            if (metadata.Columns?.Any(c => !string.IsNullOrWhiteSpace(c.Value.DecisionImpact)) == true) score += 5;
        }

        return Math.Min(score, 100); // Cap at 100
    }

    private string GenerateTitle(TableAnalysis tableAnalysis, int score)
    {
        var priority = score >= 80 ? "Critical" :
                      score >= 60 ? "High-priority" :
                      score >= 40 ? "Medium-priority" : "Low-priority";

        var domain = tableAnalysis.Domain?.ToLowerInvariant() ?? "data";
        var tableType = tableAnalysis.Type.ToString().ToLowerInvariant();

        return $"{priority} {domain} {tableType} table";
    }

    private BusinessValue BuildBusinessValue(TableAnalysis tableAnalysis, ReportUsage? reportUsage)
    {
        var businessValue = new BusinessValue();
        var tableName = tableAnalysis.TableName.ToLowerInvariant();

        // Infer user roles based on table content and usage
        if (tableName.Contains("quality") || tableName.Contains("compliance") || tableName.Contains("audit"))
        {
            businessValue.UserRoles.AddRange(new[] { "Quality Managers", "Lab Supervisors", "Compliance Officers" });
            businessValue.ComplianceContext = "Supports laboratory data quality and regulatory reporting";
        }
        else if (tableName.Contains("sales") || tableName.Contains("revenue"))
        {
            businessValue.UserRoles.AddRange(new[] { "Sales Managers", "Financial Analysts", "Executive Leadership" });
            businessValue.ComplianceContext = "Financial reporting and business intelligence";
        }
        else if (tableName.Contains("inventory") || tableName.Contains("stock"))
        {
            businessValue.UserRoles.AddRange(new[] { "Operations Managers", "Supply Chain Analysts", "Procurement Teams" });
            businessValue.ComplianceContext = "Operational efficiency and supply chain management";
        }
        else
        {
            businessValue.UserRoles.Add("Business Analysts");
            businessValue.ComplianceContext = "General business intelligence and reporting";
        }

        // Build summary
        var userList = string.Join(", ", businessValue.UserRoles);
        businessValue.Summary = $"Reference data supporting business operations. Used for filtering and grouping in dashboards. Used by {userList} for supporting decisions.";

        // Add use cases
        if (reportUsage?.IsActivelyUsed == true)
        {
            businessValue.UseCases.Add("Active dashboard filtering and analysis");
            if (reportUsage.ReportCount > 3)
                businessValue.UseCases.Add("Cross-functional reporting and metrics");
        }

        return businessValue;
    }

    private UsagePatterns BuildUsagePatterns(ReportUsage? reportUsage)
    {
        var patterns = new UsagePatterns();

        if (reportUsage?.Reports == null || !reportUsage.Reports.Any())
            return patterns;

        // Aggregate visual types (would need more detailed analysis from report data)
        // For now, use heuristics based on report names and structure
        var totalPages = reportUsage.Reports.Sum(r => r.PageCount);
        patterns.PageCount = totalPages;

        // Infer common patterns - make them specific to this table's usage
        var patternsList = new List<string>();

        // Table-specific patterns based on actual usage counts
        if (reportUsage.TotalVisuals > 20)
        {
            patternsList.Add($"Primarily used in slicers ({reportUsage.TotalVisuals} visuals)");
        }
        else if (reportUsage.TotalVisuals > 10)
        {
            patternsList.Add($"Frequently used in slicers ({reportUsage.TotalVisuals} visuals)");
        }
        else if (reportUsage.TotalVisuals > 0)
        {
            patternsList.Add($"Used in {reportUsage.TotalVisuals} visual{(reportUsage.TotalVisuals > 1 ? "s" : "")}");
        }

        if (reportUsage.ReportCount > 5)
        {
            patternsList.Add($"Used across {reportUsage.ReportCount} different report pages");
        }
        else if (reportUsage.ReportCount > 1)
        {
            patternsList.Add($"Used across {reportUsage.ReportCount} report pages");
        }

        // Only add generic patterns if there's significant usage
        if (reportUsage.TotalVisuals > 5)
        {
            patternsList.Add("Displayed in KPI cards for key metric visibility");
            patternsList.Add("Used in trend and comparison charts");
            patternsList.Add("Included in detailed data tables");
        }

        patterns.CommonPatterns = patternsList;

        return patterns;
    }

    private TechnicalDetails BuildTechnicalDetails(TableAnalysis tableAnalysis)
    {
        return new TechnicalDetails
        {
            TableType = tableAnalysis.Type.ToString(),
            StorageMode = tableAnalysis.StorageMode.ToString(),
            ColumnCount = tableAnalysis.ColumnCount,
            MeasureCount = 0, // TODO: Get measure count from table model if needed
            Domain = tableAnalysis.Domain ?? "General",
            Description = tableAnalysis.Description ?? "Data table for business analysis"
        };
    }

    private string GenerateReasoning(TableAnalysis tableAnalysis, ReportUsage? reportUsage, int score)
    {
        var reasons = new List<string>();

        reasons.Add($"Table type: {tableAnalysis.Type} ({tableAnalysis.ColumnCount} columns)");
        if (reportUsage?.IsActivelyUsed == true)
            reasons.Add($"Active usage: {reportUsage.TotalVisuals} visuals across {reportUsage.ReportCount} reports");
        reasons.Add($"Score calculation: {score}/100 based on usage patterns and business impact");

        return string.Join("; ", reasons);
    }

    /// <summary>
    /// Updates the generated descriptions in the AnalysisContext with enhanced information and saves to JSON
    /// </summary>
    public async Task UpdateDescriptionsInContextAsync(
        string workspaceId,
        string? graphId,
        EnhancedDescriptionResult enhancedResult,
        Model model,
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(workspaceId))
                throw new ArgumentNullException(nameof(workspaceId));
            if (model == null)
                throw new ArgumentNullException(nameof(model));

            // Calculate current model coverage
            var coverage = _descriptionGenerator.CalculateCoverage(model);

            // Load existing persisted descriptions (if any)
            var persisted = _descriptionsPersistence.Load(workspaceId, graphId) ?? new DescriptionGenerationResult();

            // Ensure lists are initialized
            persisted.Tables ??= new List<GeneratedDescription>();
            persisted.Columns ??= new List<GeneratedDescription>();
            persisted.Measures ??= new List<GeneratedDescription>();

            // 1) Upsert enhanced TABLE descriptions
            foreach (var enhanced in enhancedResult.Tables)
            {
                var existingTable = persisted.Tables.FirstOrDefault(t =>
                    t.TableName.Equals(enhanced.TableName, StringComparison.OrdinalIgnoreCase) &&
                    t.ColumnName == null &&
                    t.MeasureName == null);

                var mapped = new GeneratedDescription
                {
                    TableName = enhanced.TableName,
                    Description = FormatEnhancedDescriptionForPersistence(enhanced),
                    Confidence = enhanced.InformativeScore >= 80 ? DescriptionConfidence.High :
                                 enhanced.InformativeScore >= 60 ? DescriptionConfidence.Medium :
                                 DescriptionConfidence.Low,
                    Reasoning = enhanced.Reasoning
                };

                if (existingTable == null) persisted.Tables.Add(mapped);
                else
                {
                    existingTable.Description = mapped.Description;
                    existingTable.Confidence = mapped.Confidence;
                    existingTable.Reasoning = mapped.Reasoning;
                }
            }

            // 2) Merge enhanced COLUMN descriptions
            foreach (var col in enhancedResult.Columns)
            {
                var existing = persisted.Columns.FirstOrDefault(c => 
                    c.TableName.Equals(col.TableName, StringComparison.OrdinalIgnoreCase) &&
                    c.ColumnName.Equals(col.ColumnName, StringComparison.OrdinalIgnoreCase));

                if (existing == null)
                {
                    persisted.Columns.Add(col);
                }
                else
                {
                    existing.Description = col.Description;
                    existing.Confidence = col.Confidence;
                    existing.Reasoning = col.Reasoning;
                }
            }

            // 3) Merge enhanced MEASURE descriptions
            foreach (var meas in enhancedResult.Measures)
            {
                var existing = persisted.Measures.FirstOrDefault(m => 
                    m.TableName.Equals(meas.TableName, StringComparison.OrdinalIgnoreCase) &&
                    m.MeasureName.Equals(meas.MeasureName, StringComparison.OrdinalIgnoreCase));

                if (existing == null)
                {
                    persisted.Measures.Add(meas);
                }
                else
                {
                    existing.Description = meas.Description;
                    existing.Confidence = meas.Confidence;
                    existing.Reasoning = meas.Reasoning;
                }
            }

            // Update coverage snapshots
            persisted.CoverageBefore = new DescriptionCoverageSummary
            {
                Tables = coverage.TableDescriptionPercentage,
                Columns = coverage.ColumnDescriptionPercentage,
                Measures = coverage.MeasureDescriptionPercentage,
                Overall = coverage.OverallPercentage
            };

            // Calculate after coverage
            var totalBefore = coverage.TotalTables + coverage.TotalColumns + coverage.TotalMeasures;
            var describedBefore = coverage.DescribedTables + coverage.DescribedColumns + coverage.DescribedMeasures;
            
            var newlyCoveredTables = enhancedResult.Tables.Count(t => coverage.TablesMissingDescriptions.Contains(t.TableName));
            var newlyCoveredColumns = enhancedResult.Columns.Count(c => coverage.ColumnsMissingDescriptions.Contains($"{c.TableName}.{c.ColumnName}"));
            var newlyCoveredMeasures = enhancedResult.Measures.Count(m => coverage.MeasuresMissingDescriptions.Contains($"{m.TableName}.{m.MeasureName}"));

            var describedAfter = describedBefore + newlyCoveredTables + newlyCoveredColumns + newlyCoveredMeasures;

            persisted.CoverageAfter = new DescriptionCoverageSummary
            {
                Tables = coverage.TotalTables == 0 ? 0 : Math.Round((coverage.DescribedTables + newlyCoveredTables) / (double)coverage.TotalTables * 100, 1),
                Columns = coverage.TotalColumns == 0 ? 0 : Math.Round((coverage.DescribedColumns + newlyCoveredColumns) / (double)coverage.TotalColumns * 100, 1),
                Measures = coverage.TotalMeasures == 0 ? 0 : Math.Round((coverage.DescribedMeasures + newlyCoveredMeasures) / (double)coverage.TotalMeasures * 100, 1),
                Overall = totalBefore == 0 ? 0 : Math.Round(describedAfter / (double)totalBefore * 100, 1)
            };

            // Save the updated descriptions back to the JSON file
            _descriptionsPersistence.Save(workspaceId, persisted, graphId);

            var filePath = _descriptionsPersistence.GetPath(workspaceId, graphId);
            _logger?.LogInformation("Updated {Count} descriptions with enriched agent intelligence for workspace {WorkspaceId}. Saved to: {FilePath}",
                persisted.TotalGenerated, workspaceId, filePath);
        }
        catch (Exception ex)
        {
            var errorMessage = $"Failed to update descriptions with enhanced information for workspace {workspaceId}: {ex.Message}";
            _logger?.LogError(ex, errorMessage);
            throw new InvalidOperationException(errorMessage, ex);
        }
    }

    /// <summary>
    /// Generates intelligent column description using available context (name patterns, data types, relationships, table context)
    /// This provides meaningful descriptions even when report information is missing.
    /// </summary>
    private string GenerateIntelligentColumnDescription(Column column, Table table, Model model)
    {
        var name = column.Name;
        var tableName = table.Name;
        var dataType = column.DataType;
        
        // Get relationships for context
        var relationships = model.Relationships.Cast<Microsoft.AnalysisServices.Tabular.SingleColumnRelationship>();
        var isForeignKey = relationships.Any(r => r.FromColumn.Name == name && r.FromTable.Name == tableName);
        var isPrimaryKey = table.Columns.Any(c => c.Name == name && c.IsKey);
        
        // Pattern-based intelligent descriptions
        // ID columns
        if (Regex.IsMatch(name, @"_ID$|_KEY$", RegexOptions.IgnoreCase))
        {
            var entity = Regex.Replace(name, @"(_ID$|_KEY$)", "", RegexOptions.IgnoreCase);
            if (isPrimaryKey)
            {
                return $"Primary key uniquely identifying each {HumanizeColumnName(entity)} record in the {HumanizeTableName(tableName)} table.";
            }
            else if (isForeignKey)
            {
                var relatedTable = relationships
                    .FirstOrDefault(r => r.FromColumn.Name == name && r.FromTable.Name == tableName)?
                    .ToTable?.Name;
                if (relatedTable != null)
                {
                    return $"Foreign key reference to {HumanizeTableName(relatedTable)} dimension for relationship filtering and joins.";
                }
                return $"Foreign key reference to {HumanizeColumnName(entity)} dimension.";
            }
            return $"Identifier field for {HumanizeColumnName(entity)} reference.";
        }
        
        // Date/Time columns
        if (Regex.IsMatch(name, @"(_DT$|_DTS$|_DATE$|DATE_|_TIME$|_TS$)", RegexOptions.IgnoreCase) || 
            dataType == DataType.DateTime)
        {
            var eventName = InferDateEvent(name, tableName);
            return $"Timestamp recording when {eventName} occurred, used for time-based filtering and temporal analysis.";
        }
        
        // Amount/Quantity/Numeric columns
        if (Regex.IsMatch(name, @"(_AMT$|_AMOUNT$|_QTY$|_QUANTITY$|_CNT$|_COUNT$|_VALUE$|_VAL$)", RegexOptions.IgnoreCase) ||
            (dataType == DataType.Double || dataType == DataType.Int64 || dataType == DataType.Decimal))
        {
            var metricType = InferMetricType(name, tableName);
            var currency = InferCurrency(name, tableName);
            if (!string.IsNullOrEmpty(currency))
            {
                return $"Numeric {metricType} value in {currency} for financial aggregation and analysis in {HumanizeTableName(tableName)}.";
            }
            return $"Numeric {metricType} value for aggregation and quantitative analysis in {HumanizeTableName(tableName)}.";
        }
        
        // Name/Description/Text columns
        if (Regex.IsMatch(name, @"(_NAME$|_NM$|_DESC$|_DESCRIPTION$|_TEXT$|_LABEL$)", RegexOptions.IgnoreCase) ||
            dataType == DataType.String)
        {
            var entity = InferEntity(name, tableName);
            return $"Human-readable {entity} label or text field for display, filtering, and categorization in {HumanizeTableName(tableName)}.";
        }
        
        // Boolean/Flag columns
        if (Regex.IsMatch(name, @"(^IS_|^HAS_|_FLAG$|_IND$|_BOOL$)", RegexOptions.IgnoreCase) ||
            dataType == DataType.Boolean)
        {
            var condition = HumanizeColumnName(Regex.Replace(name, @"(^IS_|^HAS_|_FLAG$|_IND$|_BOOL$)", "", RegexOptions.IgnoreCase));
            return $"Boolean indicator flagging whether {condition.ToLower()} condition is true for records in {HumanizeTableName(tableName)}.";
        }
        
        // Status columns
        if (Regex.IsMatch(name, @"STATUS|STATE", RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name, tableName);
            return $"Workflow status or state indicator for {entity} processing lifecycle in {HumanizeTableName(tableName)}.";
        }
        
        // Code columns
        if (Regex.IsMatch(name, @"(_CODE$|_CD$)", RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name, tableName);
            return $"Coded identifier or classification code for {entity} categorization in {HumanizeTableName(tableName)}.";
        }
        
        // Percentage columns
        if (Regex.IsMatch(name, @"(_PCT$|_PERCENT$|_RATE$)", RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name, tableName);
            return $"Percentage or rate value representing {entity} ratio or proportion in {HumanizeTableName(tableName)}.";
        }
        
        // Table context-based fallback
        var tableContext = InferTableContext(tableName);
        var columnContext = HumanizeColumnName(name);
        
        return $"{columnContext} field in {tableContext} table, used for {InferColumnPurpose(name, dataType, tableName)}.";
    }
    
    private string HumanizeColumnName(string name)
    {
        return Regex.Replace(name, @"[_\-]", " ").Trim();
    }
    
    private string HumanizeTableName(string tableName)
    {
        // Remove common prefixes
        var cleaned = Regex.Replace(tableName, @"^(fact_|fct_|txn_|dim_|ref_|d_)", "", RegexOptions.IgnoreCase);
        return HumanizeColumnName(cleaned);
    }
    
    private string InferDateEvent(string columnName, string tableName)
    {
        var lower = columnName.ToLowerInvariant();
        if (lower.Contains("created") || lower.Contains("create")) return "record was created";
        if (lower.Contains("updated") || lower.Contains("update") || lower.Contains("modified")) return "record was last updated";
        if (lower.Contains("deleted") || lower.Contains("delete")) return "record was deleted";
        if (lower.Contains("effective") || lower.Contains("valid")) return "record becomes effective";
        if (lower.Contains("expir") || lower.Contains("end")) return "record expires";
        if (lower.Contains("transaction") || lower.Contains("txn")) return "transaction occurred";
        if (lower.Contains("event")) return "event occurred";
        return "activity occurred";
    }
    
    private string InferMetricType(string columnName, string tableName)
    {
        var lower = columnName.ToLowerInvariant();
        if (lower.Contains("amt") || lower.Contains("amount") || lower.Contains("value") || lower.Contains("val")) return "monetary";
        if (lower.Contains("qty") || lower.Contains("quantity")) return "quantity";
        if (lower.Contains("cnt") || lower.Contains("count")) return "count";
        if (lower.Contains("rate") || lower.Contains("pct") || lower.Contains("percent")) return "rate";
        return "numeric";
    }
    
    private string InferCurrency(string columnName, string tableName)
    {
        var lower = columnName.ToLowerInvariant();
        if (lower.Contains("eur") || lower.Contains("euro")) return "Euros (EUR)";
        if (lower.Contains("usd") || lower.Contains("dollar")) return "US Dollars (USD)";
        if (lower.Contains("gbp") || lower.Contains("pound")) return "British Pounds (GBP)";
        if (lower.Contains("currency") || lower.Contains("curr")) return "currency";
        return string.Empty;
    }
    
    private string InferEntity(string columnName, string tableName)
    {
        var lower = columnName.ToLowerInvariant();
        // Remove common suffixes
        var cleaned = Regex.Replace(lower, @"(_id$|_key$|_name$|_code$|_status$|_date$)", "", RegexOptions.IgnoreCase);
        // Remove table prefix if present
        var tablePrefix = Regex.Match(tableName, @"^(fact_|fct_|txn_|dim_|ref_|d_)(.+)", RegexOptions.IgnoreCase);
        if (tablePrefix.Success)
        {
            var prefix = tablePrefix.Groups[1].Value.ToLowerInvariant();
            cleaned = cleaned.Replace(prefix, "");
        }
        return HumanizeColumnName(cleaned);
    }
    
    private string InferTableContext(string tableName)
    {
        if (Regex.IsMatch(tableName, @"^(fact_|fct_|txn_)", RegexOptions.IgnoreCase))
            return "transactional fact";
        if (Regex.IsMatch(tableName, @"^(dim_|ref_|d_)", RegexOptions.IgnoreCase))
            return "reference dimension";
        if (Regex.IsMatch(tableName, @"date|calendar|time", RegexOptions.IgnoreCase))
            return "date dimension";
        return "data";
    }
    
    private string InferColumnPurpose(string columnName, DataType dataType, string tableName)
    {
        if (dataType == DataType.DateTime) return "time-based analysis and filtering";
        if (dataType == DataType.String) return "text-based filtering and categorization";
        if (dataType == DataType.Boolean) return "conditional filtering and flagging";
        if (dataType == DataType.Double || dataType == DataType.Decimal || dataType == DataType.Int64)
            return "numeric aggregation and calculations";
        return "data storage and analysis";
    }

    /// <summary>
    /// Formats enhanced description for persistence in the JSON file
    /// </summary>
    private string FormatEnhancedDescriptionForPersistence(EnhancedTableDescription enhanced)
    {
        var parts = new List<string>();

        // Start with the original technical description
        if (!string.IsNullOrWhiteSpace(enhanced.TechnicalDetails.Description))
        {
            parts.Add(enhanced.TechnicalDetails.Description);
        }

        // Add usage information
        if (enhanced.ReportUsage.IsActivelyUsed)
        {
            parts.Add($"Used in {enhanced.ReportUsage.TotalVisuals} visuals across {enhanced.ReportUsage.ReportCount} report pages.");
        }
        else
        {
            parts.Add("Not used in reports.");
        }

        // Add business value context
        if (!string.IsNullOrWhiteSpace(enhanced.BusinessValue.ComplianceContext))
        {
            parts.Add(enhanced.BusinessValue.ComplianceContext);
        }

        return string.Join(" ", parts);
    }
}
