using System;
using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Metadata;
using System.Text.Json;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Enhanced description generation service that enriches descriptions with business,
/// usage, and lineage context from ABIS slices and report analysis.
/// Extends the base DescriptionGenerationService with multi-perspective enrichment.
/// </summary>
public interface IEnhancedDescriptionGenerationService : IDescriptionGenerationService
{
    /// <summary>
    /// Generates enriched descriptions with business, usage, and lineage context.
    /// Falls back to pattern-based generation when ABIS context is unavailable.
    /// </summary>
    DescriptionGenerationResult GenerateEnrichedDescriptions(
        Model model,
        DescriptionCoverage coverage,
        int coverageThreshold,
        AnalysisContext context);
    
    /// <summary>
    /// Generates enriched descriptions with business, usage, and lineage context.
    /// Falls back to pattern-based generation when ABIS context is unavailable.
    /// </summary>
    DescriptionGenerationResult GenerateEnrichedDescriptions(
        Model model,
        DescriptionCoverage coverage,
        int coverageThreshold,
        AnalysisContext context,
        string descriptionTargets);
}

/// <summary>
/// Implementation of enhanced description generation with multi-perspective enrichment.
/// </summary>
public class EnhancedDescriptionGenerationService : DescriptionGenerationService, IEnhancedDescriptionGenerationService
{
    private readonly ILogger<EnhancedDescriptionGenerationService>? _logger;
    
    // Component services (will be created in subsequent phases)
    private readonly InformativeScoreCalculator _scoreCalculator;
    private readonly BusinessContextExtractor _businessExtractor;
    private readonly UsageContextExtractor _usageExtractor;
    private readonly LineageContextExtractor _lineageExtractor;
    private readonly DescriptionComposer _composer;
    
    public EnhancedDescriptionGenerationService(ILogger<EnhancedDescriptionGenerationService>? logger = null)
        : base(logger)
    {
        _logger = logger;
        
        // Initialize component services
        _scoreCalculator = new InformativeScoreCalculator();
        _businessExtractor = new BusinessContextExtractor();
        _usageExtractor = new UsageContextExtractor();
        _lineageExtractor = new LineageContextExtractor();
        _composer = new DescriptionComposer();
    }
    
    /// <summary>
    /// Generates enriched descriptions with all available context.
    /// Falls back to base pattern-based generation if ABIS context unavailable.
    /// </summary>
    public DescriptionGenerationResult GenerateEnrichedDescriptions(
        Model model,
        DescriptionCoverage coverage,
        int coverageThreshold,
        AnalysisContext context)
    {
        return GenerateEnrichedDescriptions(model, coverage, coverageThreshold, context, "tables,columns,measures");
    }

    /// <summary>
    /// Generates enriched descriptions with all available context.
    /// Falls back to base pattern-based generation if ABIS context unavailable.
    /// </summary>
    public DescriptionGenerationResult GenerateEnrichedDescriptions(
        Model model,
        DescriptionCoverage coverage,
        int coverageThreshold,
        AnalysisContext context,
        string descriptionTargets)
    {
        try
        {
            // Extract enrichment context from AnalysisContext
            var enrichmentContext = ExtractEnrichmentContext(context);
            
            if (!enrichmentContext.HasAbisContext && !enrichmentContext.HasReportUsageData)
            {
                _logger?.LogWarning("No ABIS context or report usage data available. Falling back to pattern-based generation.");
                return GenerateMissingDescriptions(model, coverage, coverageThreshold, descriptionTargets);
            }
            
            _logger?.LogInformation("Generating enriched descriptions with ABIS context (Workspace: {HasWS}, Lineage: {HasGL}, Report: {HasReport}). Targets: {Targets}",
                enrichmentContext.WorkspaceSlice != null,
                enrichmentContext.GraphLineageSlice != null,
                enrichmentContext.HasReportUsageData,
                descriptionTargets);
            
            // For quality improvement: if coverage is 100%, regenerate ALL descriptions with enrichment
            DescriptionCoverage effectiveCoverage;
            if (!coverage.HasMissingDescriptions)
            {
                _logger?.LogInformation("Coverage is 100% - regenerating all descriptions with enhanced context for quality improvement");
                effectiveCoverage = CreateFullRegenerationCoverage(model, coverage, descriptionTargets);
            }
            else
            {
                effectiveCoverage = coverage;
            }
            
            // Generate base descriptions using pattern-based logic
            var baseResult = GenerateMissingDescriptions(model, effectiveCoverage, coverageThreshold, descriptionTargets);
            
            var targets = ParseDescriptionTargets(descriptionTargets);
            
            // Enrich table descriptions
            if (targets.IncludeTables)
            {
            for (int i = 0; i < baseResult.Tables.Count; i++)
            {
                var tableDesc = baseResult.Tables[i];
                var table = model.Tables.Find(tableDesc.TableName);
                if (table == null) continue;
                
                // Calculate informative score
                var score = _scoreCalculator.CalculateTableScore(tableDesc.TableName, enrichmentContext.ReportAnalysis);
                
                // Extract business context
                var businessContext = _businessExtractor.ExtractBusinessContext(tableDesc.TableName, enrichmentContext.WorkspaceSlice);
                
                // Extract usage context
                var usageContext = _usageExtractor.ExtractUsageContext(tableDesc.TableName, enrichmentContext.ReportAnalysis);
                
                // Extract lineage context
                var lineageContext = _lineageExtractor.ExtractLineageContext(tableDesc.TableName, enrichmentContext.GraphLineageSlice);
                
                // Compose enriched description
                var enrichedDesc = _composer.ComposeTableDescription(
                    table, score, businessContext, usageContext, lineageContext, null, tableDesc.Description);
                
                // Update with enriched description
                tableDesc.Description = enrichedDesc;
                // Always set confidence based on informative score (don't keep existing Low)
                tableDesc.Confidence = score.Score >= 70 ? DescriptionConfidence.High : 
                                      score.Score >= 30 ? DescriptionConfidence.Medium : 
                                      DescriptionConfidence.Low;
                tableDesc.Reasoning = $"Enriched with {(enrichmentContext.HasReportUsageData ? "report usage" : "")}{(enrichmentContext.HasAbisContext ? ", ABIS context" : "")}. {tableDesc.Reasoning}";
            }
            }
            
            // Enrich column descriptions
            if (targets.IncludeColumns)
            {
            for (int i = 0; i < baseResult.Columns.Count; i++)
            {
                var colDesc = baseResult.Columns[i];
                var table = model.Tables.Find(colDesc.TableName);
                var column = table?.Columns.Find(colDesc.ColumnName);
                if (column == null) continue;
                
                // Calculate informative score
                var score = _scoreCalculator.CalculateColumnScore(colDesc.TableName, colDesc.ColumnName ?? string.Empty, enrichmentContext.ReportAnalysis);
                
                // Extract business context
                var businessContext = _businessExtractor.ExtractBusinessContext(colDesc.TableName, enrichmentContext.WorkspaceSlice);
                
                // Extract usage context
                var usageContext = _usageExtractor.ExtractColumnUsageContext(colDesc.TableName, colDesc.ColumnName ?? string.Empty, enrichmentContext.ReportAnalysis);
                
                // Ensure we have a meaningful base description before composing
                // If description is empty, minimal (just "."), or too short, generate intelligent fallback
                var baseDesc = colDesc.Description;
                if (string.IsNullOrWhiteSpace(baseDesc) || 
                    baseDesc.Trim() == "." || 
                    baseDesc.Trim().Length < 10)
                {
                    // Use the intelligent fallback from DescriptionComposer
                    // It will handle this automatically, but we can also pre-generate here if needed
                    // The ComposeColumnDescription will use its intelligent fallback if baseDesc is still minimal
                }
                
                // Compose enriched description with model and table for intelligent context research
                // Will use intelligent fallback if baseDesc is minimal, researching relationships and measures first
                var enrichedDesc = _composer.ComposeColumnDescription(
                    column, colDesc.TableName, score, businessContext, usageContext, null, baseDesc, model, table);
                
                // Update with enriched description
                colDesc.Description = enrichedDesc;
                // Always set confidence based on informative score
                colDesc.Confidence = score.Score >= 50 ? DescriptionConfidence.High :
                                    score.Score >= 20 ? DescriptionConfidence.Medium :
                                    DescriptionConfidence.Low;
            }
            }
            
            // Enrich measure descriptions
            if (targets.IncludeMeasures)
            {
            for (int i = 0; i < baseResult.Measures.Count; i++)
            {
                var measureDesc = baseResult.Measures[i];
                var table = model.Tables.Find(measureDesc.TableName);
                var measure = table?.Measures.Cast<Measure>().FirstOrDefault(m => m.Name == measureDesc.MeasureName);
                if (measure == null) continue;
                
                // Calculate informative score
                var score = _scoreCalculator.CalculateMeasureScore(measureDesc.TableName, measureDesc.MeasureName ?? string.Empty, enrichmentContext.ReportAnalysis);
                
                // Extract business context
                var businessContext = _businessExtractor.ExtractBusinessContext(measureDesc.TableName, enrichmentContext.WorkspaceSlice);
                
                // Extract usage context
                var usageContext = _usageExtractor.ExtractMeasureUsageContext(measureDesc.TableName, measureDesc.MeasureName ?? string.Empty, enrichmentContext.ReportAnalysis);
                
                // Extract lineage context (measures can be used by other measures)
                var lineageContext = _lineageExtractor.ExtractLineageContext(measureDesc.TableName, enrichmentContext.GraphLineageSlice);
                
                // Compose enriched description
                var enrichedDesc = _composer.ComposeMeasureDescription(
                    measure, measureDesc.TableName, score, businessContext, usageContext, lineageContext, null, measureDesc.Description);
                
                // Update with enriched description
                measureDesc.Description = enrichedDesc;
                // Always set confidence based on informative score
                measureDesc.Confidence = score.Score >= 70 ? DescriptionConfidence.High :
                                        score.Score >= 30 ? DescriptionConfidence.Medium :
                                        DescriptionConfidence.Low;
            }
            }
            
            // Recalculate coverage after enrichment (baseResult.CoverageAfter was calculated before enrichment)
            var totalBefore = effectiveCoverage.TotalTables + effectiveCoverage.TotalColumns + effectiveCoverage.TotalMeasures;
            var describedBefore = effectiveCoverage.DescribedTables + effectiveCoverage.DescribedColumns + effectiveCoverage.DescribedMeasures;
            var describedAfter = describedBefore + baseResult.TotalGenerated;

            baseResult.CoverageAfter = new DescriptionCoverageSummary
            {
                Tables = effectiveCoverage.TotalTables == 0 ? 0 : Math.Round((effectiveCoverage.DescribedTables + baseResult.Tables.Count) / (double)effectiveCoverage.TotalTables * 100, 1),
                Columns = effectiveCoverage.TotalColumns == 0 ? 0 : Math.Round((effectiveCoverage.DescribedColumns + baseResult.Columns.Count) / (double)effectiveCoverage.TotalColumns * 100, 1),
                Measures = effectiveCoverage.TotalMeasures == 0 ? 0 : Math.Round((effectiveCoverage.DescribedMeasures + baseResult.Measures.Count) / (double)effectiveCoverage.TotalMeasures * 100, 1),
                Overall = totalBefore == 0 ? 0 : Math.Round(describedAfter / (double)totalBefore * 100, 1)
            };

            // Post-process descriptions to remove contradictions and boilerplate
            PostProcessDescriptions(baseResult, enrichmentContext);

            _logger?.LogInformation("Successfully enriched {Total} descriptions with multi-perspective context. Coverage: {Before:F1}% -> {After:F1}%", 
                baseResult.TotalGenerated, baseResult.CoverageBefore.Overall, baseResult.CoverageAfter.Overall);
            
            return baseResult;
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "Error during enriched description generation. Falling back to pattern-based generation.");
            return GenerateMissingDescriptions(model, coverage, coverageThreshold, descriptionTargets);
        }
    }
    
    /// <summary>
    /// Extracts enrichment context from AnalysisContext.SharedState.
    /// </summary>
    private EnrichmentContext ExtractEnrichmentContext(AnalysisContext context)
    {
        return new EnrichmentContext
        {
            WorkspaceSlice = context.GetData<System.Text.Json.Nodes.JsonNode>("workspaceSlice"),
            GraphLineageSlice = context.GetData<System.Text.Json.Nodes.JsonNode>("graphLineageSlice"),
            ToonReportSlice = context.GetData<System.Text.Json.Nodes.JsonNode>("toonReportSlice"),
            ReportAnalysis = context.GetData<Models.Documentation.Enrichment.ReportPageAnalysisResult>("reportPageAnalysis")
        };
    }
    
    /// <summary>
    /// Creates a coverage object that marks ALL items as missing for full regeneration.
    /// Used when coverage is 100% but we want to enhance existing descriptions with ABIS context.
    /// </summary>
    private DescriptionCoverage CreateFullRegenerationCoverage(Model model, DescriptionCoverage originalCoverage, string descriptionTargets)
    {
        var targets = ParseDescriptionTargets(descriptionTargets);
        var regenerationCoverage = new DescriptionCoverage
        {
            TotalTables = originalCoverage.TotalTables,
            DescribedTables = 0, // Mark all as needing regeneration
            TotalColumns = originalCoverage.TotalColumns,
            DescribedColumns = 0,
            TotalMeasures = originalCoverage.TotalMeasures,
            DescribedMeasures = 0
        };
        
        // Add all tables to missing list (excluding hidden and system tables)
        if (targets.IncludeTables)
        {
            foreach (var table in model.Tables.Cast<Table>())
            {
                if (table.IsHidden || IsSystemTable(table.Name))
                    continue;
                
                regenerationCoverage.TablesMissingDescriptions.Add(table.Name);
            }
        }
        
        // Add all columns (excluding hidden)
        if (targets.IncludeColumns)
        {
            foreach (var table in model.Tables.Cast<Table>())
            {
                if (table.IsHidden || IsSystemTable(table.Name))
                    continue;
                
                foreach (var column in table.Columns.Cast<Column>())
                {
                    if (column.IsHidden || column.Type == ColumnType.RowNumber)
                        continue;
                    
                    regenerationCoverage.ColumnsMissingDescriptions.Add($"{table.Name}.{column.Name}");
                }
            }
        }
        
        // Add all measures (excluding hidden)
        if (targets.IncludeMeasures)
        {
            foreach (var table in model.Tables.Cast<Table>())
            {
                if (table.IsHidden || IsSystemTable(table.Name))
                    continue;
                
                foreach (var measure in table.Measures.Cast<Measure>())
                {
                    if (measure.IsHidden)
                        continue;
                    
                    regenerationCoverage.MeasuresMissingDescriptions.Add($"{table.Name}.{measure.Name}");
                }
            }
        }
        
        return regenerationCoverage;
    }
    
    /// <summary>
    /// Checks if a table is a system table that should be excluded.
    /// </summary>
    private static bool IsSystemTable(string tableName)
    {
        return tableName.StartsWith("LocalDateTable_", StringComparison.OrdinalIgnoreCase) ||
               tableName.StartsWith("DateTableTemplate_", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Post-processes descriptions to remove contradictions, boilerplate, and generic endings.
    /// </summary>
    private void PostProcessDescriptions(DescriptionGenerationResult result, EnrichmentContext enrichmentContext)
    {
        foreach (var tableDesc in result.Tables)
        {
            var description = tableDesc.Description;
            var hasActiveUsage = description.Contains("**Report Usage**: Actively used", StringComparison.OrdinalIgnoreCase) ||
                                description.Contains("Actively used in", StringComparison.OrdinalIgnoreCase);

            // Remove contradictory "Not used in reports" from Technical Details when usage data exists
            if (enrichmentContext.HasReportUsageData && hasActiveUsage)
            {
                // Remove "Not used in reports" from Technical Details section
                description = System.Text.RegularExpressions.Regex.Replace(
                    description,
                    @"(\*\*Technical Details\*\*:.*?)(\.\s*Not used in reports\.)(\s*General business intelligence and reporting)?",
                    "$1",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);

                // Remove standalone "Not used in reports" when it contradicts active usage
                description = System.Text.RegularExpressions.Regex.Replace(
                    description,
                    @"(Actively used in \d+ visuals.*?)(\.\s*Not used in reports\.)",
                    "$1",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Singleline);
            }

            // Remove generic "General business intelligence and reporting" ending
            description = System.Text.RegularExpressions.Regex.Replace(
                description,
                @"\.\s*General business intelligence and reporting\s*$",
                ".",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Multiline);

            // Remove standalone "Not used in reports. General business intelligence and reporting" when usage data exists
            if (enrichmentContext.HasReportUsageData && hasActiveUsage)
            {
                description = System.Text.RegularExpressions.Regex.Replace(
                    description,
                    @"\.\s*Not used in reports\.\s*General business intelligence and reporting",
                    ".",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }

            // Clean up any remaining "Not used in reports" when usage data clearly shows active usage
            if (hasActiveUsage)
            {
                // Remove any remaining "Not used in reports" text
                description = System.Text.RegularExpressions.Regex.Replace(
                    description,
                    @"\.\s*Not used in reports\.\s*",
                    ". ",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }

            tableDesc.Description = description.Trim();
        }
    }
}

