using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Service for auto-generating descriptions for tables, columns, and measures
/// based on naming conventions and patterns
/// </summary>
public interface IDescriptionGenerationService
{
    /// <summary>
    /// Generates missing descriptions for tables, columns, and measures
    /// </summary>
    DescriptionGenerationResult GenerateMissingDescriptions(
        Model model,
        DescriptionCoverage coverage,
        int coverageThreshold);
    
    /// <summary>
    /// Generates missing descriptions for specified targets (tables, columns, measures)
    /// </summary>
    DescriptionGenerationResult GenerateMissingDescriptions(
        Model model,
        DescriptionCoverage coverage,
        int coverageThreshold,
        string descriptionTargets);
    
    /// <summary>
    /// Calculates description coverage for the model
    /// </summary>
    DescriptionCoverage CalculateCoverage(Model model);
    
    /// <summary>
    /// Creates the agent action payload for write_model_descriptions
    /// </summary>
    AgentActionPayload CreateAgentActionPayload(DescriptionGenerationResult result);
}

/// <summary>
/// Implementation of description generation based on naming patterns
/// </summary>
public class DescriptionGenerationService : IDescriptionGenerationService
{
    private readonly ILogger<DescriptionGenerationService>? _logger;

    public DescriptionGenerationService(ILogger<DescriptionGenerationService>? logger = null)
    {
        _logger = logger;
    }

    public DescriptionCoverage CalculateCoverage(Model model)
    {
        var coverage = new DescriptionCoverage();
        
        foreach (var table in model.Tables.Cast<Table>())
        {
            // Skip hidden and system tables
            if (table.IsHidden || IsSystemTable(table.Name))
                continue;
                
            coverage.TotalTables++;
            if (!string.IsNullOrWhiteSpace(table.Description))
                coverage.DescribedTables++;
            else
                coverage.TablesMissingDescriptions.Add(table.Name);
            
            foreach (var column in table.Columns.Cast<Column>())
            {
                // Skip hidden and row number columns
                if (column.IsHidden || column.Type == ColumnType.RowNumber)
                    continue;
                    
                coverage.TotalColumns++;
                if (!string.IsNullOrWhiteSpace(column.Description))
                    coverage.DescribedColumns++;
                else
                    coverage.ColumnsMissingDescriptions.Add($"{table.Name}.{column.Name}");
            }
            
            foreach (var measure in table.Measures.Cast<Measure>())
            {
                if (measure.IsHidden)
                    continue;
                    
                coverage.TotalMeasures++;
                if (!string.IsNullOrWhiteSpace(measure.Description))
                    coverage.DescribedMeasures++;
                else
                    coverage.MeasuresMissingDescriptions.Add($"{table.Name}.{measure.Name}");
            }
        }
        
        return coverage;
    }

    public DescriptionGenerationResult GenerateMissingDescriptions(
        Model model,
        DescriptionCoverage coverage,
        int coverageThreshold)
    {
        return GenerateMissingDescriptions(model, coverage, coverageThreshold, "tables,columns,measures");
    }

    public DescriptionGenerationResult GenerateMissingDescriptions(
        Model model,
        DescriptionCoverage coverage,
        int coverageThreshold,
        string descriptionTargets)
    {
        var targets = ParseDescriptionTargets(descriptionTargets);
        var result = new DescriptionGenerationResult
        {
            CoverageBefore = new DescriptionCoverageSummary
            {
                Tables = coverage.TableDescriptionPercentage,
                Columns = coverage.ColumnDescriptionPercentage,
                Measures = coverage.MeasureDescriptionPercentage,
                Overall = coverage.OverallPercentage
            }
        };

        // Always generate descriptions for missing items regardless of coverage
        // (Threshold parameter retained for backward compatibility but no longer gates generation)
        _logger?.LogInformation("Generating descriptions for model with {Coverage:F1}% coverage (missing: {MissingTables} tables, {MissingCols} columns, {MissingMeasures} measures). Targets: {Targets}",
            coverage.OverallPercentage,
            coverage.TablesMissingDescriptions.Count,
            coverage.ColumnsMissingDescriptions.Count,
            coverage.MeasuresMissingDescriptions.Count,
            descriptionTargets);

        // Build relationship map for context
        var relationships = model.Relationships.Cast<SingleColumnRelationship>().ToList();

        // Generate table descriptions
        if (targets.IncludeTables)
        {
            foreach (var tableName in coverage.TablesMissingDescriptions)
            {
                var table = model.Tables.Find(tableName);
                if (table == null) continue;

                var generated = GenerateTableDescription(table, relationships);
                if (generated != null)
                {
                    result.Tables.Add(generated);
                }
            }
        }

        // Generate column descriptions
        if (targets.IncludeColumns)
        {
            foreach (var fullName in coverage.ColumnsMissingDescriptions)
            {
                var parts = fullName.Split('.', 2);
                if (parts.Length != 2) continue;

                var table = model.Tables.Find(parts[0]);
                var column = table?.Columns.Find(parts[1]);
                if (column == null) continue;

                var generated = GenerateColumnDescription(column, table!);
                if (generated != null)
                {
                    result.Columns.Add(generated);
                }
            }
        }

        // Generate measure descriptions
        if (targets.IncludeMeasures)
        {
            foreach (var fullName in coverage.MeasuresMissingDescriptions)
            {
                var parts = fullName.Split('.', 2);
                if (parts.Length != 2) continue;

                var table = model.Tables.Find(parts[0]);
                var measure = table?.Measures.Cast<Measure>().FirstOrDefault(m => m.Name == parts[1]);
                if (measure == null) continue;

                var generated = GenerateMeasureDescription(measure, table!.Name);
                if (generated != null)
                {
                    result.Measures.Add(generated);
                }
            }
        }

        // Calculate coverage after
        var totalBefore = coverage.TotalTables + coverage.TotalColumns + coverage.TotalMeasures;
        var describedBefore = coverage.DescribedTables + coverage.DescribedColumns + coverage.DescribedMeasures;
        var describedAfter = describedBefore + result.TotalGenerated;

        result.CoverageAfter = new DescriptionCoverageSummary
        {
            Tables = coverage.TotalTables == 0 ? 0 : Math.Round((coverage.DescribedTables + result.Tables.Count) / (double)coverage.TotalTables * 100, 1),
            Columns = coverage.TotalColumns == 0 ? 0 : Math.Round((coverage.DescribedColumns + result.Columns.Count) / (double)coverage.TotalColumns * 100, 1),
            Measures = coverage.TotalMeasures == 0 ? 0 : Math.Round((coverage.DescribedMeasures + result.Measures.Count) / (double)coverage.TotalMeasures * 100, 1),
            Overall = totalBefore == 0 ? 0 : Math.Round(describedAfter / (double)totalBefore * 100, 1)
        };

        _logger?.LogInformation("Generated {Total} descriptions: {Tables} tables, {Columns} columns, {Measures} measures. Coverage: {Before:F1}% -> {After:F1}%",
            result.TotalGenerated, result.Tables.Count, result.Columns.Count, result.Measures.Count,
            result.CoverageBefore.Overall, result.CoverageAfter.Overall);

        return result;
    }

    /// <summary>
    /// Parses description targets string (e.g., "tables,columns,measures" or "tables") into flags.
    /// </summary>
    protected static DescriptionTargetFlags ParseDescriptionTargets(string descriptionTargets)
    {
        if (string.IsNullOrWhiteSpace(descriptionTargets))
            return new DescriptionTargetFlags { IncludeTables = true, IncludeColumns = true, IncludeMeasures = true };

        var targets = descriptionTargets.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.ToLowerInvariant())
            .ToHashSet();

        return new DescriptionTargetFlags
        {
            IncludeTables = targets.Contains("tables") || targets.Contains("table"),
            IncludeColumns = targets.Contains("columns") || targets.Contains("column"),
            IncludeMeasures = targets.Contains("measures") || targets.Contains("measure"),
            IncludeConnections = targets.Contains("connections") || targets.Contains("connection")
        };
    }

    /// <summary>
    /// Flags indicating which description targets to generate.
    /// </summary>
    protected class DescriptionTargetFlags
    {
        public bool IncludeTables { get; set; }
        public bool IncludeColumns { get; set; }
        public bool IncludeMeasures { get; set; }
        public bool IncludeConnections { get; set; }
    }

    public AgentActionPayload CreateAgentActionPayload(DescriptionGenerationResult result)
    {
        return new AgentActionPayload
        {
            Tool = "write_model_descriptions",
            Params = new WriteDescriptionsParams
            {
                Confirm = true,
                OverwriteExisting = false,
                Tables = result.Tables.Select(t => new TableDescriptionPayload
                {
                    TableName = t.TableName,
                    Description = t.Description
                }).ToList(),
                Columns = result.Columns.Select(c => new ColumnDescriptionPayload
                {
                    TableName = c.TableName,
                    ColumnName = c.ColumnName!,
                    Description = c.Description
                }).ToList(),
                Measures = result.Measures.Select(m => new MeasureDescriptionPayload
                {
                    TableName = m.TableName,
                    MeasureName = m.MeasureName!,
                    Description = m.Description
                }).ToList()
            },
            UserPrompt = $"I've generated {result.Tables.Count} table descriptions, " +
                        $"{result.Columns.Count} column descriptions, and " +
                        $"{result.Measures.Count} measure descriptions. " +
                        "Would you like me to write these to the Power BI model?"
        };
    }

    #region Table Description Generation

    private GeneratedDescription? GenerateTableDescription(Table table, List<SingleColumnRelationship> relationships)
    {
        var name = table.Name;
        var columnCount = table.Columns.Count;
        var measureCount = table.Measures.Count;
        
        // Get related tables for context
        var relatedTables = relationships
            .Where(r => r.FromTable.Name == name)
            .Select(r => r.ToTable.Name.Replace("ref_", "").Replace("dim_", ""))
            .Take(5)
            .ToList();

        string description;
        DescriptionConfidence confidence;
        string reasoning;

        // Fact tables
        if (Regex.IsMatch(name, @"^(txn_|fact_|fct_)", RegexOptions.IgnoreCase))
        {
            var domain = InferDomain(table);
            description = $"Fact table containing transactional {domain} data";
            if (relatedTables.Any())
            {
                description += $" with relationships to {string.Join(", ", relatedTables)} dimensions.";
            }
            else
            {
                description += ".";
            }
            confidence = DescriptionConfidence.High;
            reasoning = "Matched fact table naming pattern (txn_/fact_/fct_ prefix)";
        }
        // Dimension tables
        else if (Regex.IsMatch(name, @"^(ref_|dim_|d_)", RegexOptions.IgnoreCase))
        {
            var isHistorical = Regex.IsMatch(name, @"_old$", RegexOptions.IgnoreCase);
            var baseName = Regex.Replace(name, @"^(ref_|dim_|d_)", "", RegexOptions.IgnoreCase);
            baseName = Regex.Replace(baseName, @"_old$", "", RegexOptions.IgnoreCase);
            var domain = Humanize(baseName);
            
            description = isHistorical
                ? $"Historical snapshot of {domain} dimension for audit compliance and point-in-time analysis."
                : $"Reference dimension containing {domain} master data for filtering and categorization.";
            confidence = DescriptionConfidence.High;
            reasoning = "Matched dimension table naming pattern (ref_/dim_/d_ prefix)";
        }
        // Date tables
        else if (Regex.IsMatch(name, @"date|calendar|time", RegexOptions.IgnoreCase))
        {
            description = "Date dimension providing calendar attributes for time-based analysis and filtering.";
            confidence = DescriptionConfidence.High;
            reasoning = "Matched date table naming pattern";
        }
        // Measures table
        else if (Regex.IsMatch(name, @"measure", RegexOptions.IgnoreCase) || (measureCount > 5 && columnCount <= 3))
        {
            description = $"Central measures table containing {measureCount} calculated DAX KPIs for dashboard analytics.";
            confidence = DescriptionConfidence.High;
            reasoning = "Matched measures table pattern (name contains 'measure' or high measure count with few columns)";
        }
        // Bridge/link tables
        else if (Regex.IsMatch(name, @"^(bridge_|link_|map_)", RegexOptions.IgnoreCase) || IsBridgeTable(table, relationships))
        {
            description = "Bridge table enabling many-to-many relationships between dimensions.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched bridge table pattern (bridge_/link_/map_ prefix or structural pattern)";
        }
        // Parameter/selector tables
        else if (Regex.IsMatch(name, @"selector|param|filter|slicer", RegexOptions.IgnoreCase))
        {
            description = "Parameter table for dynamic filtering and report interactivity.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched parameter table naming pattern";
        }
        // Fallback
        else
        {
            var humanName = Humanize(name);
            description = $"Data table containing {columnCount} columns for {humanName} analysis.";
            confidence = DescriptionConfidence.Low;
            reasoning = "Generic fallback pattern - no specific pattern matched";
        }

        return new GeneratedDescription
        {
            TableName = name,
            Description = description,
            Confidence = confidence,
            Reasoning = reasoning
        };
    }

    #endregion

    #region Column Description Generation

    private GeneratedDescription? GenerateColumnDescription(Column column, Table table)
    {
        var name = column.Name;
        var tableName = table.Name;

        string description;
        DescriptionConfidence confidence = DescriptionConfidence.Medium;
        string reasoning;

        // ID columns
        if (Regex.IsMatch(name, @"_ID$", RegexOptions.IgnoreCase))
        {
            var entity = Regex.Replace(name, @"_ID$", "", RegexOptions.IgnoreCase);
            var isPrimaryKey = IsPrimaryKey(column, table);
            
            if (isPrimaryKey)
            {
                description = $"Primary key uniquely identifying each {Humanize(entity)} record.";
                confidence = DescriptionConfidence.High;
                reasoning = "Matched primary key pattern (_ID suffix matching table base name)";
            }
            else
            {
                description = $"Foreign key reference to {Humanize(entity)} dimension.";
                confidence = DescriptionConfidence.High;
                reasoning = "Matched foreign key pattern (_ID suffix)";
            }
        }
        // Date columns
        else if (Regex.IsMatch(name, @"(_DT$|_DTS$|_DATE$|DATE_)", RegexOptions.IgnoreCase) || 
                 column.DataType == DataType.DateTime)
        {
            var eventName = InferDateEvent(name);
            description = $"Timestamp recording when {eventName} occurred.";
            confidence = DescriptionConfidence.High;
            reasoning = "Matched date column pattern";
        }
        // Audit columns
        else if (Regex.IsMatch(name, @"^AUD_", RegexOptions.IgnoreCase))
        {
            description = GetAuditColumnDescription(name);
            confidence = DescriptionConfidence.High;
            reasoning = "Matched audit column pattern (AUD_ prefix)";
        }
        // Status columns
        else if (Regex.IsMatch(name, @"STATUS", RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name);
            description = $"Workflow status indicator for {entity} processing state.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched status column pattern";
        }
        // Count/amount columns
        else if (Regex.IsMatch(name, @"(_CNT$|_COUNT$|_AMT$|_AMOUNT$|_QTY$)", RegexOptions.IgnoreCase))
        {
            var metricType = InferMetricType(name);
            description = $"Numeric {metricType} value for aggregation and analysis.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched numeric column pattern (_CNT/_COUNT/_AMT/_AMOUNT/_QTY suffix)";
        }
        // Name/description columns
        else if (Regex.IsMatch(name, @"(_NAME$|_NM$|_DESC$|DESCRIPTION)", RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name);
            description = $"Human-readable {entity} label for display and filtering.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched name/description column pattern";
        }
        // Flag/boolean columns
        else if (Regex.IsMatch(name, @"(^IS_|^HAS_|_FLAG$|_IND$)", RegexOptions.IgnoreCase))
        {
            var condition = Humanize(Regex.Replace(name, @"(^IS_|^HAS_|_FLAG$|_IND$)", "", RegexOptions.IgnoreCase));
            description = $"Boolean indicator for {condition.ToLower()} status.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched flag/indicator column pattern";
        }
        // Fallback
        else
        {
            description = $"Business data field for {Humanize(name).ToLower()}.";
            confidence = DescriptionConfidence.Low;
            reasoning = "Generic fallback pattern";
        }

        return new GeneratedDescription
        {
            TableName = tableName,
            ColumnName = name,
            Description = description,
            Confidence = confidence,
            Reasoning = reasoning
        };
    }

    #endregion

    #region Measure Description Generation

    private GeneratedDescription? GenerateMeasureDescription(Measure measure, string tableName)
    {
        var name = measure.Name;
        var expression = measure.Expression ?? "";

        string description;
        DescriptionConfidence confidence = DescriptionConfidence.Medium;
        string reasoning;

        // Count measures
        if (Regex.IsMatch(name, @"COUNT|CNT", RegexOptions.IgnoreCase) || 
            Regex.IsMatch(expression, @"COUNTROWS|DISTINCTCOUNT", RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name);
            description = $"Count metric calculating the number of {entity} records.";
            confidence = DescriptionConfidence.High;
            reasoning = "Matched count measure pattern";
        }
        // Percentage measures
        else if (Regex.IsMatch(name, @"(_PCT$|_PERCENT|%)", RegexOptions.IgnoreCase) || 
                 Regex.IsMatch(expression, @"DIVIDE", RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name);
            description = $"Percentage metric showing the ratio of {entity}.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched percentage measure pattern";
        }
        // Sum measures
        else if (Regex.IsMatch(expression.Trim(), @"^SUM\s*\(", RegexOptions.IgnoreCase))
        {
            var subject = InferMeasureSubject(name, expression);
            description = $"Aggregated total of {subject} values.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched SUM measure pattern";
        }
        // Has Data flags
        else if (Regex.IsMatch(name, @"^Has Data", RegexOptions.IgnoreCase) || 
                 Regex.IsMatch(expression, @"ISEMPTY|NOT ISEMPTY", RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name);
            description = $"Data availability flag indicating whether {entity} contains records in current filter context.";
            confidence = DescriptionConfidence.High;
            reasoning = "Matched data availability flag pattern";
        }
        // Time intelligence
        else if (Regex.IsMatch(expression, @"YTD|MTD|QTD|LY|PY|SAMEPERIOD|DATEADD", RegexOptions.IgnoreCase))
        {
            var comparison = InferTimeComparison(expression);
            description = $"Time intelligence measure for {comparison} analysis.";
            confidence = DescriptionConfidence.High;
            reasoning = "Matched time intelligence pattern";
        }
        // Average measures
        else if (Regex.IsMatch(expression.Trim(), @"^AVERAGE\s*\(", RegexOptions.IgnoreCase))
        {
            var subject = InferMeasureSubject(name, expression);
            description = $"Average calculation of {subject} values.";
            confidence = DescriptionConfidence.Medium;
            reasoning = "Matched AVERAGE measure pattern";
        }
        // Min/Max measures
        else if (Regex.IsMatch(expression.Trim(), @"^(MIN|MAX)\s*\(", RegexOptions.IgnoreCase))
        {
            var func = expression.Trim().StartsWith("MIN", StringComparison.OrdinalIgnoreCase) ? "minimum" : "maximum";
            var subject = InferMeasureSubject(name, expression);
            description = $"Returns the {func} {subject} value.";
            confidence = DescriptionConfidence.Medium;
            reasoning = $"Matched {func.ToUpper()} measure pattern";
        }
        // Fallback
        else
        {
            description = $"Calculated metric for {Humanize(name).ToLower()} analysis.";
            confidence = DescriptionConfidence.Low;
            reasoning = "Generic fallback pattern";
        }

        return new GeneratedDescription
        {
            TableName = tableName,
            MeasureName = name,
            Description = description,
            Confidence = confidence,
            Reasoning = reasoning
        };
    }

    #endregion

    #region Helper Methods

    private static bool IsSystemTable(string tableName)
    {
        return tableName.StartsWith("LocalDateTable_", StringComparison.OrdinalIgnoreCase) ||
               tableName.StartsWith("DateTableTemplate_", StringComparison.OrdinalIgnoreCase);
    }

    private static string Humanize(string name)
    {
        // Remove common prefixes
        var result = Regex.Replace(name, @"^(ref_|dim_|txn_|fact_|fct_)", "", RegexOptions.IgnoreCase);
        // Replace underscores with spaces
        result = result.Replace("_", " ");
        // Insert spaces before capitals in camelCase
        result = Regex.Replace(result, @"([a-z])([A-Z])", "$1 $2");
        // Title case
        result = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(result.ToLower());
        return result.Trim();
    }

    private static string InferDomain(Table table)
    {
        var name = table.Name.ToLower();
        
        if (Regex.IsMatch(name, @"labware|lims", RegexOptions.IgnoreCase)) return "laboratory";
        if (Regex.IsMatch(name, @"sample", RegexOptions.IgnoreCase)) return "sample testing";
        if (Regex.IsMatch(name, @"lot", RegexOptions.IgnoreCase)) return "lot/batch";
        if (Regex.IsMatch(name, @"product", RegexOptions.IgnoreCase)) return "product";
        if (Regex.IsMatch(name, @"result", RegexOptions.IgnoreCase)) return "test result";
        if (Regex.IsMatch(name, @"order", RegexOptions.IgnoreCase)) return "order";
        if (Regex.IsMatch(name, @"sales|revenue", RegexOptions.IgnoreCase)) return "sales";
        if (Regex.IsMatch(name, @"customer|client", RegexOptions.IgnoreCase)) return "customer";
        if (Regex.IsMatch(name, @"inventory|stock", RegexOptions.IgnoreCase)) return "inventory";
        
        // Extract from name after prefix
        var baseName = Regex.Replace(name, @"^(txn_|fact_|fct_).*?_", "", RegexOptions.IgnoreCase);
        return Humanize(baseName).ToLower();
    }

    private static bool IsBridgeTable(Table table, List<SingleColumnRelationship> relationships)
    {
        var incoming = relationships.Count(r => r.ToTable.Name == table.Name);
        var outgoing = relationships.Count(r => r.FromTable.Name == table.Name);
        return incoming >= 2 && outgoing == 0 && table.Columns.Count <= 5;
    }

    private static bool IsPrimaryKey(Column column, Table table)
    {
        var baseTableName = Regex.Replace(table.Name, @"^(ref_|dim_|txn_|fact_)", "", RegexOptions.IgnoreCase);
        baseTableName = Regex.Replace(baseTableName, @"_old$", "", RegexOptions.IgnoreCase);
        var expectedPK = $"{baseTableName}_ID";
        return string.Equals(column.Name, expectedPK, StringComparison.OrdinalIgnoreCase);
    }

    private static string InferDateEvent(string columnName)
    {
        var name = columnName.ToUpper();
        if (name.Contains("CRT") || name.Contains("CREATE")) return "the record was created";
        if (name.Contains("UPD") || name.Contains("UPDATE") || name.Contains("MOD")) return "the record was last updated";
        if (name.Contains("LD") || name.Contains("LOAD")) return "the data was loaded";
        if (name.Contains("START")) return "the process started";
        if (name.Contains("END") || name.Contains("COMPLETE")) return "the process completed";
        if (name.Contains("SHIP")) return "the item was shipped";
        if (name.Contains("ORDER")) return "the order was placed";
        return "the event";
    }

    private static string GetAuditColumnDescription(string columnName)
    {
        var upper = columnName.ToUpper();
        return upper switch
        {
            "AUD_CRT_DTS" => "Record creation timestamp for audit trail.",
            "AUD_UPD_DTS" => "Last update timestamp for change tracking.",
            "AUD_LD_DTS" => "Data load timestamp from source system.",
            "AUD_SRC_SYS_ID" => "Source system identifier for data lineage.",
            "AUD_HASH_VAL" => "Hash value for detecting record changes.",
            "AUD_FILE_NM" => "Source file name for data lineage tracking.",
            "AUD_LD_BTCH_ID" => "Load batch identifier for ETL tracking.",
            _ => "Audit field for data governance and compliance."
        };
    }

    private static string InferEntity(string name)
    {
        // Remove common prefixes/suffixes
        var result = Regex.Replace(name, @"(^Has Data |_CNT$|_COUNT$|_PCT$|_PERCENT$|_STATUS$|_NAME$|_NM$)", "", RegexOptions.IgnoreCase);
        return Humanize(result).ToLower();
    }

    private static string InferMetricType(string name)
    {
        var upper = name.ToUpper();
        if (upper.Contains("CNT") || upper.Contains("COUNT")) return "count";
        if (upper.Contains("AMT") || upper.Contains("AMOUNT")) return "amount";
        if (upper.Contains("QTY")) return "quantity";
        return "value";
    }

    private static string InferMeasureSubject(string measureName, string expression)
    {
        // Try to extract column name from expression
        var match = Regex.Match(expression, @"\[([^\]]+)\]");
        if (match.Success)
        {
            return Humanize(match.Groups[1].Value).ToLower();
        }
        return Humanize(measureName).ToLower();
    }

    private static string InferTimeComparison(string expression)
    {
        var upper = expression.ToUpper();
        if (upper.Contains("YTD")) return "year-to-date";
        if (upper.Contains("MTD")) return "month-to-date";
        if (upper.Contains("QTD")) return "quarter-to-date";
        if (upper.Contains("LY") || upper.Contains("SAMEPERIODLASTYEAR")) return "same period last year";
        if (upper.Contains("PY")) return "prior year";
        if (upper.Contains("DATEADD")) return "period-over-period";
        return "time comparison";
    }

    #endregion
}
