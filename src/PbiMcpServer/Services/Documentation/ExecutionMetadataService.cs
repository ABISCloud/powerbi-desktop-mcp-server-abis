using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Metadata;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Generates execution metadata document for autodoc debugging
/// </summary>
public class ExecutionMetadataService
{
    private readonly ILogger<ExecutionMetadataService>? _logger;

    public ExecutionMetadataService(ILogger<ExecutionMetadataService>? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Generates execution metadata markdown document
    /// </summary>
    public string GenerateExecutionMetadata(AnalysisContext context, AutodocRequest request, AutodocResult result)
    {
        var sb = new StringBuilder();
        
        sb.AppendLine("# Autodoc Execution Metadata");
        sb.AppendLine($"**Generated:** {DateTime.UtcNow:yyyy-MM-dd HH:mm:ss} UTC");
        sb.AppendLine($"**Execution ID:** {Guid.NewGuid()}");
        sb.AppendLine();
        
        // Execution Summary
        sb.AppendLine("## Execution Summary");
        sb.AppendLine();
        sb.AppendLine($"| Metric | Value |");
        sb.AppendLine($"|--------|-------|");
        sb.AppendLine($"| **Status** | {(result.Success ? "✅ Success" : "❌ Failed")} |");
        sb.AppendLine($"| **Generated At** | {result.GeneratedAt:yyyy-MM-dd HH:mm:ss} UTC |");
        sb.AppendLine($"| **Markdown Length** | {result.Markdown?.Length ?? 0:N0} characters (~{((result.Markdown?.Length ?? 0) / 2000):F0} pages) |");
        var errorCount = string.IsNullOrEmpty(result.Error) ? 0 : 1;
        sb.AppendLine($"| **Errors** | {errorCount} |");
        sb.AppendLine($"| **Warnings** | {result.Warnings.Count} |");
        if (result.DescriptionCoverage != null)
        {
            sb.AppendLine($"| **Description Coverage** | Tables {result.DescriptionCoverage.TableDescriptionPercentage:F1}% / Columns {result.DescriptionCoverage.ColumnDescriptionPercentage:F1}% |");
        }
        if (result.ReportCompleteness != null)
        {
            sb.AppendLine($"| **Report Completeness** | {result.ReportCompleteness.Score:F0}% |");
        }
        sb.AppendLine();
        
        // Request Parameters
        sb.AppendLine("## Request Parameters");
        sb.AppendLine();
        sb.AppendLine($"| Parameter | Value |");
        sb.AppendLine($"|-----------|-------|");
        sb.AppendLine($"| **Project Name** | {request.ProjectName} |");
        sb.AppendLine($"| **Client Name** | {request.ClientName} |");
        sb.AppendLine($"| **Skip Description Validation** | {request.SkipDescriptionValidation} |");
        sb.AppendLine($"| **Description Coverage Threshold** | {request.DescriptionCoverageThreshold}% |");
        sb.AppendLine();
        
        // Phase Execution Details
        sb.AppendLine("## Phase Execution Details");
        sb.AppendLine();
        sb.AppendLine("| Phase # | Phase Name | Status | Errors | Warnings |");
        sb.AppendLine("|---------|------------|--------|--------|----------|");
        
        foreach (var phaseResult in result.PhaseResults.OrderBy(p => p.Value.PhaseNumber))
        {
            var status = phaseResult.Value.Success ? "✅" : "❌";
            var errors = phaseResult.Value.Errors.Count;
            var warnings = phaseResult.Value.Warnings.Count;
            
            sb.AppendLine($"| {phaseResult.Value.PhaseNumber} | {phaseResult.Value.PhaseName} | {status} | {errors} | {warnings} |");
        }
        sb.AppendLine();
        
        // Model Statistics
        sb.AppendLine("## Model Statistics");
        sb.AppendLine();
        var tableCount = context.SharedState.GetValueOrDefault("tableCount", 0);
        var relationshipCount = context.SharedState.GetValueOrDefault("relationshipCount", 0);
        var measureCount = context.SharedState.GetValueOrDefault("measureCount", 0);
        var columnCount = context.SharedState.GetValueOrDefault("columnCount", 0);
        
        sb.AppendLine($"| Metric | Count |");
        sb.AppendLine($"|--------|-------|");
        sb.AppendLine($"| **Tables** | {tableCount} |");
        sb.AppendLine($"| **Relationships** | {relationshipCount} |");
        sb.AppendLine($"| **Measures** | {measureCount} |");
        sb.AppendLine($"| **Columns** | {columnCount} |");
        sb.AppendLine();

        if (result.DescriptionCoverage != null)
        {
            sb.AppendLine("## Description Coverage");
            sb.AppendLine();
            sb.AppendLine($"- Tables described: {result.DescriptionCoverage.DescribedTables}/{result.DescriptionCoverage.TotalTables} ({result.DescriptionCoverage.TableDescriptionPercentage:F1}%)");
            sb.AppendLine($"- Columns described: {result.DescriptionCoverage.DescribedColumns}/{result.DescriptionCoverage.TotalColumns} ({result.DescriptionCoverage.ColumnDescriptionPercentage:F1}%)");
            if (result.DescriptionCoverage.TablesMissingDescriptions.Any())
            {
                sb.AppendLine($"- Tables missing descriptions: {string.Join(", ", result.DescriptionCoverage.TablesMissingDescriptions.Take(10))}{(result.DescriptionCoverage.TablesMissingDescriptions.Count > 10 ? " ..." : string.Empty)}");
            }
            if (result.DescriptionCoverage.ColumnsMissingDescriptions.Any())
            {
                sb.AppendLine($"- Columns missing descriptions: {string.Join(", ", result.DescriptionCoverage.ColumnsMissingDescriptions.Take(10))}{(result.DescriptionCoverage.ColumnsMissingDescriptions.Count > 10 ? " ..." : string.Empty)}");
            }
            sb.AppendLine();
        }

        if (result.ReportCompleteness != null)
        {
            sb.AppendLine("## Report Completeness");
            sb.AppendLine();
            sb.AppendLine($"- Score: {result.ReportCompleteness.Score:F0}%");
            sb.AppendLine($"- Toon slice: {(result.ReportCompleteness.HasToonSlice ? "available" : "missing")}");
            if (result.ReportCompleteness.PageCount.HasValue)
                sb.AppendLine($"- Pages detected: {result.ReportCompleteness.PageCount}");
            if (result.ReportCompleteness.VisualCount.HasValue)
                sb.AppendLine($"- Visuals detected: {result.ReportCompleteness.VisualCount}");
            if (result.ReportCompleteness.Missing.Any())
                sb.AppendLine($"- Missing: {string.Join(", ", result.ReportCompleteness.Missing)}");
            sb.AppendLine();
        }
        
        // Process Flow Detection
        var processFlow = context.GetData<ProcessFlow>("processFlow");
        if (processFlow != null)
        {
            sb.AppendLine("## Process Flow Detection");
            sb.AppendLine();
            sb.AppendLine($"**Process Name:** {processFlow.ProcessName}");
            sb.AppendLine($"**Description:** {processFlow.Description ?? "Not provided"}");
            sb.AppendLine($"**Steps Detected:** {processFlow.Steps.Count}");
            sb.AppendLine();
            
            if (processFlow.Steps.Any())
            {
                sb.AppendLine("| Step # | Step Name | Tables |");
                sb.AppendLine("|--------|-----------|--------|");
                foreach (var step in processFlow.Steps.OrderBy(s => s.Order))
                {
                    var tableNames = string.Join(", ", step.TableNames.Take(5));
                    if (step.TableNames.Count > 5)
                        tableNames += $" ... (+{step.TableNames.Count - 5} more)";
                    sb.AppendLine($"| {step.Order} | {step.StepName} | {tableNames} |");
                }
                sb.AppendLine();
            }
        }
        
        // Domain Analysis
        var primaryDomain = context.GetData<string>("primaryDomain");
        var domainPatterns = context.GetData<List<string>>("domainPatterns");
        if (!string.IsNullOrEmpty(primaryDomain) || (domainPatterns != null && domainPatterns.Any()))
        {
            sb.AppendLine("## Domain Analysis");
            sb.AppendLine();
            if (!string.IsNullOrEmpty(primaryDomain))
            {
                sb.AppendLine($"**Primary Domain:** {primaryDomain}");
            }
            if (domainPatterns != null && domainPatterns.Any())
            {
                sb.AppendLine($"**Domain Patterns Detected:** {domainPatterns.Count}");
                sb.AppendLine();
                foreach (var pattern in domainPatterns)
                {
                    sb.AppendLine($"- {pattern}");
                }
            }
            sb.AppendLine();
        }
        
        // Enrichment Statistics
        var tables = context.GetData<List<TableAnalysis>>("tables");
        if (tables != null && tables.Any())
        {
            sb.AppendLine("## Column Description Enrichment");
            sb.AppendLine();
            var totalColumns = tables.Sum(t => t.ColumnDetails.Count);
            var columnsWithDescriptions = tables.Sum(t => 
                t.ColumnDetails.Count(c => !string.IsNullOrWhiteSpace(c.BusinessMeaning) && 
                    !c.BusinessMeaning.Equals("Business data field", StringComparison.OrdinalIgnoreCase) &&
                    !c.BusinessMeaning.Equals("Unique identifier", StringComparison.OrdinalIgnoreCase) &&
                    c.BusinessMeaning.Length > 20));
            var genericDescriptions = tables.Sum(t => 
                t.ColumnDetails.Count(c => string.IsNullOrWhiteSpace(c.BusinessMeaning) || 
                    c.BusinessMeaning.Equals("Business data field", StringComparison.OrdinalIgnoreCase) ||
                    c.BusinessMeaning.Length <= 20));
            
            sb.AppendLine($"| Metric | Count | Percentage |");
            sb.AppendLine($"|--------|-------|------------|");
            sb.AppendLine($"| **Total Columns** | {totalColumns} | 100% |");
            sb.AppendLine($"| **Enriched Descriptions** | {columnsWithDescriptions} | {(totalColumns > 0 ? (columnsWithDescriptions * 100.0 / totalColumns):0):F1}% |");
            sb.AppendLine($"| **Generic Descriptions** | {genericDescriptions} | {(totalColumns > 0 ? (genericDescriptions * 100.0 / totalColumns):0):F1}% |");
            sb.AppendLine();
            
            // Tables with missing descriptions
            var tablesWithoutDescriptions = tables.Where(t => string.IsNullOrWhiteSpace(t.Description)).ToList();
            if (tablesWithoutDescriptions.Any())
            {
                sb.AppendLine($"**Tables Without Descriptions:** {tablesWithoutDescriptions.Count}");
                sb.AppendLine();
                sb.AppendLine("| Table Name | Domain | Type | Columns |");
                sb.AppendLine("|------------|--------|------|---------|");
                foreach (var table in tablesWithoutDescriptions.Take(20))
                {
                    sb.AppendLine($"| {table.TableName} | {table.Domain ?? "N/A"} | {table.Type ?? "N/A"} | {table.ColumnDetails.Count} |");
                }
                if (tablesWithoutDescriptions.Count > 20)
                {
                    sb.AppendLine($"| ... | ... | ... | ... |");
                    sb.AppendLine($"| *({tablesWithoutDescriptions.Count - 20} more tables)* | | | |");
                }
                sb.AppendLine();
            }
        }
        
        // Errors and Warnings
        if (!string.IsNullOrEmpty(result.Error) || result.Warnings.Any())
        {
            sb.AppendLine("## Errors and Warnings");
            sb.AppendLine();
            
            if (!string.IsNullOrEmpty(result.Error))
            {
                sb.AppendLine("### Errors");
                sb.AppendLine();
                sb.AppendLine($"- ❌ {result.Error}");
                sb.AppendLine();
            }
            
            if (result.Warnings.Any())
            {
                sb.AppendLine("### Warnings");
                sb.AppendLine();
                foreach (var warning in result.Warnings)
                {
                    sb.AppendLine($"- ⚠️ {warning}");
                }
                sb.AppendLine();
            }
        }
        
        // Token Usage (if available)
        var tokenUsage = result.TokenUsage;
        if (tokenUsage != null)
        {
            sb.AppendLine("## Token Usage");
            sb.AppendLine();
            sb.AppendLine($"| Metric | Value |");
            sb.AppendLine($"|--------|-------|");
            sb.AppendLine($"| **Input Tokens** | {tokenUsage.InputTokens:N0} |");
            sb.AppendLine($"| **Output Tokens** | {tokenUsage.OutputTokens:N0} |");
            sb.AppendLine($"| **Total Tokens** | {tokenUsage.TotalTokens:N0} |");
            sb.AppendLine();
        }
        
        // Consulting Value Metrics (if available)
        var roiMetrics = result.ROIMetrics;
        if (roiMetrics != null)
        {
            sb.AppendLine("## Consulting Value Metrics");
            sb.AppendLine();
            sb.AppendLine($"| Metric | Value |");
            sb.AppendLine($"|--------|-------|");
            sb.AppendLine($"| **Consulting-Equivalent Hours** | {roiMetrics.ConsultingEquivalentHours:F1} hours |");
            sb.AppendLine($"| **Conservative Value (€180/h)** | {roiMetrics.ConservativeValue:F0} EUR |");
            sb.AppendLine($"| **Market Value (€220/h)** | {roiMetrics.MarketValue:F0} EUR |");
            sb.AppendLine($"| **Big-4 Value (€280/h)** | {roiMetrics.Big4Value:F0} EUR |");
            sb.AppendLine($"| **Product Cost** | {roiMetrics.ProductCost:F0} EUR |");
            sb.AppendLine($"| **ROI (Conservative)** | {roiMetrics.ConservativeROI:F0}% |");
            sb.AppendLine($"| **ROI (Market)** | {roiMetrics.MarketROI:F0}% |");
            sb.AppendLine($"| **ROI (Big-4)** | {roiMetrics.Big4ROI:F0}% |");
            sb.AppendLine();
        }
        
        // Context Data Summary
        sb.AppendLine("## Context Data Summary");
        sb.AppendLine();
        sb.AppendLine("| Data Key | Present |");
        sb.AppendLine("|----------|---------|");
        var dataKeys = new[] { "tables", "relationships", "measures", "columns", "processFlow", "primaryDomain", "domainPatterns", "businessContext", "compliance", "dbml", "powerQueryTables" };
        foreach (var key in dataKeys)
        {
            var present = context.SharedState.ContainsKey(key) ? "✅" : "❌";
            sb.AppendLine($"| {key} | {present} |");
        }
        sb.AppendLine();
        
        sb.AppendLine("---");
        sb.AppendLine($"*Generated by Autodoc Execution Metadata Service*");
        
        return sb.ToString();
    }
    
    private string FormatTimeSpan(TimeSpan timeSpan)
    {
        if (timeSpan.TotalDays >= 1)
            return $"{timeSpan.TotalDays:F1} days";
        if (timeSpan.TotalHours >= 1)
            return $"{timeSpan.TotalHours:F1} hours";
        if (timeSpan.TotalMinutes >= 1)
            return $"{timeSpan.TotalMinutes:F1} minutes";
        return $"{timeSpan.TotalSeconds:F1} seconds";
    }
}
