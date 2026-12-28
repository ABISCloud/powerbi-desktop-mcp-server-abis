using System.Collections.Generic;
using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Composes concise descriptions from context sources.
/// Focuses on key facts without verbose boilerplate.
/// </summary>
public class DescriptionComposer
{
    /// <summary>
    /// Composes concise table description.
    /// </summary>
    public string ComposeTableDescription(
        Table table,
        InformativeScore score,
        BusinessContext business,
        UsageContext usage,
        LineageContext lineage,
        QualityContext? quality,
        string technicalDescription)
    {
        var parts = new List<string>();
        
        if (business.TableClassifications.TryGetValue(table.Name, out var classification))
        {
            parts.Add($"{classification} table");
        }

        if (business.TableDescriptions.TryGetValue(table.Name, out var stakeholderDesc))
        {
            parts.Add(stakeholderDesc);
        }
        else if (!string.IsNullOrEmpty(technicalDescription))
        {
            parts.Add(technicalDescription);
        }

        if (business.RowCount.HasValue)
        {
            var sizeText = business.SizeMb.HasValue ? $" ({business.SizeMb.Value:F2} MB)" : string.Empty;
            parts.Add($"Contains {business.RowCount.Value:N0} rows{sizeText}");
        }
        
        if (usage.IsOrphaned)
        {
            parts.Add("Flagged as unused in current reports");
        }
        else if (usage.IsUsed && score.VisualCount > 0)
        {
            var usageDesc = $"Used in {score.VisualCount} visuals";
            if (usage.SlicerCount > 0)
            {
                usageDesc += $" including {usage.SlicerCount} slicers";
            }
            parts.Add(usageDesc);
        }

        if (business.Perspectives.Any())
        {
            var roles = string.Join(", ", business.Perspectives.Select(p => p.Role).Distinct());
            parts.Add($"Used by: {roles}");
        }

        if (quality != null && quality.MaintainabilityScore.HasValue)
        {
            var level = string.IsNullOrWhiteSpace(quality.MaintainabilityLevel) ? "Maintainability" : quality.MaintainabilityLevel;
            parts.Add($"{level} ({quality.MaintainabilityScore.Value:F1}/10)");
        }
        
        return string.Join(". ", parts.Where(p => !string.IsNullOrWhiteSpace(p))).Trim() + ".";
    }
    
    /// <summary>
    /// Composes concise column description.
    /// Uses intelligent fallbacks when technicalDescription is empty or minimal.
    /// Researches available context (relationships, measures, table structure) before describing.
    /// </summary>
    public string ComposeColumnDescription(
        Column column,
        string tableName,
        InformativeScore score,
        BusinessContext business,
        UsageContext usage,
        QualityContext? quality,
        string technicalDescription,
        Model? model = null,
        Table? table = null)
    {
        var parts = new List<string>();
        
        // Always ensure we have a meaningful base description
        // If technicalDescription is empty, minimal (just "."), or too short, use intelligent fallback
        var baseDescription = technicalDescription;
        if (string.IsNullOrWhiteSpace(baseDescription) || 
            baseDescription.Trim() == "." || 
            baseDescription.Trim().Length < 10)
        {
            // Generate intelligent fallback by researching available context first
            // If context exists (relationships, measures, table structure), use it for richer descriptions
            // Otherwise, fall back to pattern matching
            baseDescription = GenerateIntelligentFallback(column, tableName, model, table);
        }
        
        if (!string.IsNullOrWhiteSpace(baseDescription))
        {
            parts.Add(baseDescription);
        }

        if (usage.IsOrphaned)
        {
            parts.Add("Flagged as unused");
        }
        else if (score.VisualCount > 0)
        {
            parts.Add($"Used in {score.VisualCount} visuals");
        }

        if (quality != null && quality.MaintainabilityScore.HasValue)
        {
            var level = string.IsNullOrWhiteSpace(quality.MaintainabilityLevel) ? "Maintainability" : quality.MaintainabilityLevel;
            parts.Add($"{level} ({quality.MaintainabilityScore.Value:F1}/10)");
        }
        
        var result = string.Join(". ", parts.Where(p => !string.IsNullOrWhiteSpace(p))).Trim();
        return string.IsNullOrEmpty(result) ? baseDescription : result + ".";
    }
    
    /// <summary>
    /// Generates intelligent fallback description by researching available context first.
    /// Research order:
    /// 1. Relationships (foreign keys, primary keys) - richest context
    /// 2. Measure dependencies (if column is used in measures) - shows business purpose
    /// 3. Table structure and other columns - provides domain context
    /// 4. Pattern matching (name patterns, data types) - fallback when no context available
    /// This ensures we always have a meaningful description even without report information.
    /// </summary>
    private string GenerateIntelligentFallback(Column column, string tableName, Model? model = null, Table? table = null)
    {
        var name = column.Name;
        var dataType = column.DataType;
        
        // STEP 1: Research relationships first (richest context)
        if (model != null && table != null)
        {
            var relationshipContext = ResearchRelationshipContext(column, table, model);
            if (!string.IsNullOrWhiteSpace(relationshipContext))
            {
                return relationshipContext;
            }
        }
        
        // STEP 2: Research measure dependencies (shows business purpose)
        if (model != null && table != null)
        {
            var measureContext = ResearchMeasureDependencyContext(column, table, model);
            if (!string.IsNullOrWhiteSpace(measureContext))
            {
                return measureContext;
            }
        }
        
        // STEP 3: Research table structure and other columns (domain context)
        if (table != null)
        {
            var tableContext = ResearchTableStructureContext(column, table);
            if (!string.IsNullOrWhiteSpace(tableContext))
            {
                return tableContext;
            }
        }
        
        // STEP 4: Pattern matching fallback (when no context available)
        return GeneratePatternBasedDescription(column, tableName);
    }
    
    /// <summary>
    /// Researches relationship context to understand column's role in data model.
    /// </summary>
    private string? ResearchRelationshipContext(Column column, Table table, Model model)
    {
        var name = column.Name;
        var relationships = model.Relationships.Cast<Microsoft.AnalysisServices.Tabular.SingleColumnRelationship>();
        
        // Check if this is a foreign key (outgoing relationship)
        var outgoingRel = relationships.FirstOrDefault(r => 
            r.FromTable.Name == table.Name && 
            r.FromColumn.Name == name);
        
        if (outgoingRel != null)
        {
            var relatedTable = HumanizeTableName(outgoingRel.ToTable.Name);
            var relatedColumn = HumanizeName(outgoingRel.ToColumn.Name);
            
            // Check if related table has descriptive columns
            var relatedTableObj = model.Tables.Find(outgoingRel.ToTable.Name);
            if (relatedTableObj != null)
            {
                var nameColumn = relatedTableObj.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>()
                    .FirstOrDefault(c => c.Name.Contains("NAME", StringComparison.OrdinalIgnoreCase) || 
                                         c.Name.Contains("DESC", StringComparison.OrdinalIgnoreCase));
                
                if (nameColumn != null)
                {
                    return $"Foreign key linking to {relatedTable} dimension for relationship filtering and joins. References {relatedColumn} to enable dimensional analysis and filtering by {relatedTable} attributes.";
                }
            }
            
            return $"Foreign key reference to {relatedTable} dimension for relationship filtering and dimensional analysis.";
        }
        
        // Check if this is a primary key (incoming relationships)
        var incomingRels = relationships.Where(r => 
            r.ToTable.Name == table.Name && 
            r.ToColumn.Name == name).ToList();
        
        if (incomingRels.Any())
        {
            var referencedBy = incomingRels.Select(r => HumanizeTableName(r.FromTable.Name)).Distinct().ToList();
            if (referencedBy.Count == 1)
            {
                return $"Primary key uniquely identifying each record in {HumanizeTableName(table.Name)}. Referenced by {referencedBy[0]} fact table for relationship joins.";
            }
            else if (referencedBy.Count > 1)
            {
                return $"Primary key uniquely identifying each record in {HumanizeTableName(table.Name)}. Referenced by {referencedBy.Count} fact tables for relationship joins.";
            }
            
            return $"Primary key uniquely identifying each record in {HumanizeTableName(table.Name)}.";
        }
        
        // Check if column name suggests it's a key but no relationship found
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"_ID$|_KEY$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            var entity = System.Text.RegularExpressions.Regex.Replace(name, @"(_ID$|_KEY$)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (column.IsKey)
            {
                return $"Primary key uniquely identifying each {HumanizeName(entity)} record in {HumanizeTableName(table.Name)}.";
            }
            return $"Identifier field for {HumanizeName(entity)} reference in {HumanizeTableName(table.Name)}.";
        }
        
        return null;
    }
    
    /// <summary>
    /// Researches measure dependencies to understand column's business purpose.
    /// </summary>
    private string? ResearchMeasureDependencyContext(Column column, Table table, Model model)
    {
        var name = column.Name;
        var columnRef = $"[{name}]";
        var fullColumnRef = $"[{table.Name}][{name}]";
        
        // Search all measures in the model for references to this column
        var measuresUsingColumn = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
            .SelectMany(t => t.Measures.Cast<Microsoft.AnalysisServices.Tabular.Measure>())
            .Where(m => !string.IsNullOrWhiteSpace(m.Expression) &&
                       (m.Expression.Contains(columnRef, StringComparison.OrdinalIgnoreCase) ||
                        m.Expression.Contains(fullColumnRef, StringComparison.OrdinalIgnoreCase)))
            .Take(5) // Limit to avoid too much processing
            .ToList();
        
        if (measuresUsingColumn.Any())
        {
            var measureNames = measuresUsingColumn.Select(m => HumanizeName(m.Name)).ToList();
            var measureCount = measuresUsingColumn.Count;
            
            // Infer business purpose from measure names
            var purpose = InferBusinessPurposeFromMeasures(measureNames, name);
            
            if (measureCount == 1)
            {
                return $"{purpose} Used in measure '{measureNames[0]}' for business calculations and analysis.";
            }
            else
            {
                return $"{purpose} Used in {measureCount} measures ({string.Join(", ", measureNames.Take(3))}{(measureCount > 3 ? "..." : "")}) for business calculations and KPI analysis.";
            }
        }
        
        return null;
    }
    
    /// <summary>
    /// Researches table structure to understand column's role in domain context.
    /// </summary>
    private string? ResearchTableStructureContext(Column column, Table table)
    {
        var name = column.Name;
        var allColumns = table.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>()
            .Where(c => !c.IsHidden && c.Type != Microsoft.AnalysisServices.Tabular.ColumnType.RowNumber)
            .Select(c => c.Name)
            .ToList();
        
        // Analyze column patterns in the table to infer domain
        var hasAmountColumns = allColumns.Any(c => c.Contains("AMT", StringComparison.OrdinalIgnoreCase) || 
                                                   c.Contains("AMOUNT", StringComparison.OrdinalIgnoreCase));
        var hasDateColumns = allColumns.Any(c => c.Contains("DATE", StringComparison.OrdinalIgnoreCase) || 
                                                 c.Contains("DT", StringComparison.OrdinalIgnoreCase));
        var hasIdColumns = allColumns.Count(c => c.EndsWith("_ID", StringComparison.OrdinalIgnoreCase) || 
                                                  c.EndsWith("_KEY", StringComparison.OrdinalIgnoreCase));
        
        // Infer domain from table structure
        var domain = InferDomainFromTableStructure(table.Name, hasAmountColumns, hasDateColumns, hasIdColumns);
        
        // Use domain context to enhance description
        if (hasAmountColumns && name.Contains("AMT", StringComparison.OrdinalIgnoreCase))
        {
            return $"Financial amount value in {domain} context for monetary aggregation and analysis.";
        }
        
        if (hasDateColumns && (name.Contains("DATE", StringComparison.OrdinalIgnoreCase) || column.DataType == DataType.DateTime))
        {
            var eventName = InferDateEvent(name);
            return $"Timestamp recording when {eventName} in {domain} context, used for time-based filtering and temporal analysis.";
        }
        
        // If table has many ID columns, this might be a dimension table
        if (hasIdColumns >= 2 && name.EndsWith("_ID", StringComparison.OrdinalIgnoreCase))
        {
            return $"Dimension key in {domain} reference table for filtering and categorization.";
        }
        
        return null;
    }
    
    /// <summary>
    /// Generates pattern-based description when no context is available.
    /// </summary>
    private string GeneratePatternBasedDescription(Column column, string tableName)
    {
        var name = column.Name;
        var dataType = column.DataType;
        
        // ID columns
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"_ID$|_KEY$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            var entity = System.Text.RegularExpressions.Regex.Replace(name, @"(_ID$|_KEY$)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return $"Identifier field for {HumanizeName(entity)} reference in {HumanizeTableName(tableName)}";
        }
        
        // Date/Time columns
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(_DT$|_DTS$|_DATE$|DATE_|_TIME$|_TS$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) || 
            dataType == DataType.DateTime)
        {
            var eventName = InferDateEvent(name);
            return $"Timestamp recording when {eventName}, used for time-based filtering and temporal analysis";
        }
        
        // Amount/Quantity/Numeric columns
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(_AMT$|_AMOUNT$|_QTY$|_QUANTITY$|_CNT$|_COUNT$|_VALUE$|_VAL$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
            (dataType == DataType.Double || dataType == DataType.Int64 || dataType == DataType.Decimal))
        {
            var metricType = InferMetricType(name);
            var currency = InferCurrency(name);
            if (!string.IsNullOrEmpty(currency))
            {
                return $"Numeric {metricType} value in {currency} for financial aggregation and analysis";
            }
            return $"Numeric {metricType} value for aggregation and quantitative analysis";
        }
        
        // Name/Description/Text columns
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(_NAME$|_NM$|_DESC$|_DESCRIPTION$|_TEXT$|_LABEL$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
            dataType == DataType.String)
        {
            var entity = InferEntity(name, tableName);
            return $"Human-readable {entity} label or text field for display, filtering, and categorization";
        }
        
        // Boolean/Flag columns
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(^IS_|^HAS_|_FLAG$|_IND$|_BOOL$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ||
            dataType == DataType.Boolean)
        {
            var condition = HumanizeName(System.Text.RegularExpressions.Regex.Replace(name, @"(^IS_|^HAS_|_FLAG$|_IND$|_BOOL$)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
            return $"Boolean indicator flagging whether {condition.ToLower()} condition is true";
        }
        
        // Status columns
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"STATUS|STATE", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name, tableName);
            return $"Workflow status or state indicator for {entity} processing lifecycle";
        }
        
        // Code columns
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(_CODE$|_CD$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name, tableName);
            return $"Coded identifier or classification code for {entity} categorization";
        }
        
        // Percentage columns
        if (System.Text.RegularExpressions.Regex.IsMatch(name, @"(_PCT$|_PERCENT$|_RATE$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            var entity = InferEntity(name, tableName);
            return $"Percentage or rate value representing {entity} ratio or proportion";
        }
        
        // Table context-based fallback
        var tableContext = InferTableContext(tableName);
        var columnContext = HumanizeName(name);
        var purpose = InferColumnPurpose(name, dataType);
        
        return $"{columnContext} field in {tableContext} table, used for {purpose}";
    }
    
    /// <summary>
    /// Infers business purpose from measure names that use this column.
    /// </summary>
    private string InferBusinessPurposeFromMeasures(List<string> measureNames, string columnName)
    {
        var allNames = string.Join(" ", measureNames).ToLowerInvariant();
        var colLower = columnName.ToLowerInvariant();
        
        if (colLower.Contains("amt") || colLower.Contains("amount") || allNames.Contains("total") || allNames.Contains("sum"))
        {
            return "Financial or quantitative metric field.";
        }
        
        if (colLower.Contains("date") || colLower.Contains("dt") || allNames.Contains("ytd") || allNames.Contains("mtd"))
        {
            return "Temporal dimension field.";
        }
        
        if (colLower.Contains("cnt") || colLower.Contains("count") || allNames.Contains("count"))
        {
            return "Counting or enumeration field.";
        }
        
        return "Business data field.";
    }
    
    /// <summary>
    /// Infers domain from table structure patterns.
    /// </summary>
    private string InferDomainFromTableStructure(string tableName, bool hasAmountColumns, bool hasDateColumns, int idColumnCount)
    {
        var nameLower = tableName.ToLowerInvariant();
        
        if (nameLower.Contains("finance") || nameLower.Contains("budget") || nameLower.Contains("cost"))
            return "financial";
        if (nameLower.Contains("sales") || nameLower.Contains("revenue"))
            return "sales";
        if (nameLower.Contains("customer") || nameLower.Contains("client"))
            return "customer relationship";
        if (nameLower.Contains("product") || nameLower.Contains("item"))
            return "product";
        if (nameLower.Contains("inventory") || nameLower.Contains("stock"))
            return "inventory";
        if (nameLower.Contains("employee") || nameLower.Contains("personnel"))
            return "human resources";
        if (nameLower.Contains("order") || nameLower.Contains("transaction"))
            return "transactional";
        
        // Infer from structure
        if (hasAmountColumns && hasDateColumns)
            return "financial transaction";
        if (idColumnCount >= 3)
            return "dimensional reference";
        
        return "business";
    }
    
    private string HumanizeName(string name)
    {
        return System.Text.RegularExpressions.Regex.Replace(name, @"[_\-]", " ").Trim();
    }
    
    private string HumanizeTableName(string tableName)
    {
        var cleaned = System.Text.RegularExpressions.Regex.Replace(tableName, @"^(fact_|fct_|txn_|dim_|ref_|d_)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return HumanizeName(cleaned);
    }
    
    private string InferDateEvent(string columnName)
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
    
    private string InferMetricType(string columnName)
    {
        var lower = columnName.ToLowerInvariant();
        if (lower.Contains("amt") || lower.Contains("amount") || lower.Contains("value") || lower.Contains("val")) return "monetary";
        if (lower.Contains("qty") || lower.Contains("quantity")) return "quantity";
        if (lower.Contains("cnt") || lower.Contains("count")) return "count";
        if (lower.Contains("rate") || lower.Contains("pct") || lower.Contains("percent")) return "rate";
        return "numeric";
    }
    
    private string InferCurrency(string columnName)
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
        var cleaned = System.Text.RegularExpressions.Regex.Replace(lower, @"(_id$|_key$|_name$|_code$|_status$|_date$)", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        var tablePrefix = System.Text.RegularExpressions.Regex.Match(tableName, @"^(fact_|fct_|txn_|dim_|ref_|d_)(.+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (tablePrefix.Success)
        {
            var prefix = tablePrefix.Groups[1].Value.ToLowerInvariant();
            cleaned = cleaned.Replace(prefix, "");
        }
        return HumanizeName(cleaned);
    }
    
    private string InferTableContext(string tableName)
    {
        if (System.Text.RegularExpressions.Regex.IsMatch(tableName, @"^(fact_|fct_|txn_)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return "transactional fact";
        if (System.Text.RegularExpressions.Regex.IsMatch(tableName, @"^(dim_|ref_|d_)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return "reference dimension";
        if (System.Text.RegularExpressions.Regex.IsMatch(tableName, @"date|calendar|time", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
            return "date dimension";
        return "data";
    }
    
    private string InferColumnPurpose(string columnName, DataType dataType)
    {
        if (dataType == DataType.DateTime) return "time-based analysis and filtering";
        if (dataType == DataType.String) return "text-based filtering and categorization";
        if (dataType == DataType.Boolean) return "conditional filtering and flagging";
        if (dataType == DataType.Double || dataType == DataType.Decimal || dataType == DataType.Int64)
            return "numeric aggregation and calculations";
        return "data storage and analysis";
    }
    
    /// <summary>
    /// Composes concise measure description.
    /// </summary>
    public string ComposeMeasureDescription(
        Measure measure,
        string tableName,
        InformativeScore score,
        BusinessContext business,
        UsageContext usage,
        LineageContext lineage,
        QualityContext? quality,
        string technicalDescription)
    {
        var parts = new List<string>();
        
        if (!string.IsNullOrEmpty(technicalDescription))
        {
            parts.Add(technicalDescription);
        }
        
        if (usage.IsOrphaned)
        {
            parts.Add("Flagged as unused");
        }
        else if (score.VisualCount > 0)
        {
            parts.Add($"Displayed in {score.VisualCount} visuals");
        }
        
        if (lineage.IsAvailable && lineage.DependentMeasures.Any())
        {
            parts.Add($"Referenced by {lineage.DependentMeasures.Count} measures");
        }

        if (quality != null && quality.MaintainabilityScore.HasValue)
        {
            var level = string.IsNullOrWhiteSpace(quality.MaintainabilityLevel) ? "Maintainability" : quality.MaintainabilityLevel;
            parts.Add($"{level} ({quality.MaintainabilityScore.Value:F1}/10)");
        }
        
        return string.Join(". ", parts.Where(p => !string.IsNullOrWhiteSpace(p))).Trim() + ".";
    }
}
