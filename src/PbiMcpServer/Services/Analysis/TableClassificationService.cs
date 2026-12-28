using Microsoft.AnalysisServices.Tabular;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Analysis;

/// <summary>
/// Classifies tables based on their role in the data model (Fact, Dimension, Bridge, etc.)
/// using relationship analysis, name patterns, and structural heuristics.
/// 
/// Key Insight: DBML relationship direction encodes table roles:
/// - FromTable (left of >) = Many side = typically FACT (has FK)
/// - ToTable (right of >) = One side = typically DIMENSION (has PK referenced)
/// </summary>
public interface ITableClassificationService
{
    /// <summary>
    /// Classifies all tables in the model
    /// </summary>
    Task<List<TableClassification>> ClassifyTablesAsync(Model model, CancellationToken cancellationToken = default);
    
    /// <summary>
    /// Classifies a single table
    /// </summary>
    TableClassification ClassifyTable(Table table, List<SingleColumnRelationship> allRelationships);
    
    /// <summary>
    /// Gets the table category as a string for display in autodoc
    /// </summary>
    string GetTableTypeString(Table table, List<SingleColumnRelationship> allRelationships);
}

/// <summary>
/// Table classification categories
/// </summary>
public enum TableCategory
{
    Fact,           // Transactional data with FKs to dimensions
    Dimension,      // Reference/lookup data being referenced by facts
    Date,           // Special time intelligence dimension
    Bridge,         // Many-to-many resolution table
    Calculated,     // DAX-generated table
    Parameter,      // What-If parameter or single-value config
    Configuration,  // System/metadata tables
    Staging,        // Unprocessed source data
    Archive,        // Historical/deprecated data
    Unknown         // Could not determine
}

/// <summary>
/// Result of table classification with confidence scoring
/// </summary>
public class TableClassification
{
    public string TableName { get; set; } = string.Empty;
    public TableCategory Category { get; set; }
    public int ConfidenceScore { get; set; }  // 0-100
    public string ConfidenceLevel => ConfidenceScore >= 80 ? "High" : ConfidenceScore >= 50 ? "Medium" : "Low";
    public List<ClassificationFactor> Factors { get; set; } = new();
    public string Reasoning { get; set; } = string.Empty;
    
    /// <summary>
    /// Relationship analysis details
    /// </summary>
    public int IncomingRelationships { get; set; }  // Count where table is ToTable (referenced)
    public int OutgoingRelationships { get; set; }  // Count where table is FromTable (references)
}

/// <summary>
/// Individual factor contributing to classification
/// </summary>
public class ClassificationFactor
{
    public string FactorName { get; set; } = string.Empty;
    public int Score { get; set; }
    public string Evidence { get; set; } = string.Empty;
    public TableCategory SuggestedCategory { get; set; }
}

/// <summary>
/// Implementation of table classification using relationship analysis and heuristics
/// </summary>
public class TableClassificationService : ITableClassificationService
{
    private readonly ILogger<TableClassificationService>? _logger;

    public TableClassificationService(ILogger<TableClassificationService>? logger = null)
    {
        _logger = logger;
    }

    public Task<List<TableClassification>> ClassifyTablesAsync(Model model, CancellationToken cancellationToken = default)
    {
        var relationships = model.Relationships
            .Cast<Relationship>()
            .OfType<SingleColumnRelationship>()
            .ToList();

        var results = new List<TableClassification>();
        
        foreach (var table in model.Tables.Cast<Table>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            var classification = ClassifyTable(table, relationships);
            results.Add(classification);
        }

        _logger?.LogInformation("Classified {Count} tables: {Summary}",
            results.Count,
            string.Join(", ", results.GroupBy(r => r.Category).Select(g => $"{g.Key}: {g.Count()}")));

        return Task.FromResult(results);
    }

    public TableClassification ClassifyTable(Table table, List<SingleColumnRelationship> allRelationships)
    {
        var classification = new TableClassification
        {
            TableName = table.Name
        };

        var factors = new List<ClassificationFactor>();
        var categoryScores = new Dictionary<TableCategory, int>();
        foreach (TableCategory cat in Enum.GetValues(typeof(TableCategory)))
        {
            categoryScores[cat] = 0;
        }

        // 1. Check for calculated table (highest priority - deterministic)
        var calcFactor = AnalyzePartitionType(table);
        if (calcFactor != null)
        {
            factors.Add(calcFactor);
            categoryScores[calcFactor.SuggestedCategory] += calcFactor.Score;
            
            // Calculated tables are deterministic
            if (calcFactor.SuggestedCategory == TableCategory.Calculated)
            {
                classification.Category = TableCategory.Calculated;
                classification.ConfidenceScore = 100;
                classification.Factors = factors;
                classification.Reasoning = calcFactor.Evidence;
                return classification;
            }
        }

        // 2. Analyze relationships (key insight: directionality determines role)
        var relFactor = AnalyzeRelationships(table, allRelationships);
        if (relFactor != null)
        {
            factors.Add(relFactor);
            categoryScores[relFactor.SuggestedCategory] += relFactor.Score;
            classification.IncomingRelationships = relFactor.Evidence.Contains("referenced by") 
                ? int.TryParse(relFactor.Evidence.Split(' ')[2], out var inCount) ? inCount : 0 
                : 0;
            classification.OutgoingRelationships = relFactor.Evidence.Contains("references") 
                ? int.TryParse(relFactor.Evidence.Split(' ')[2], out var outCount) ? outCount : 0 
                : 0;
        }

        // 3. Analyze name patterns
        var nameFactor = AnalyzeNamePatterns(table.Name);
        if (nameFactor != null)
        {
            factors.Add(nameFactor);
            categoryScores[nameFactor.SuggestedCategory] += nameFactor.Score;
        }

        // 4. Analyze column structure
        var colFactor = AnalyzeColumnStructure(table);
        if (colFactor != null)
        {
            factors.Add(colFactor);
            categoryScores[colFactor.SuggestedCategory] += colFactor.Score;
        }

        // 5. Analyze date table characteristics
        var dateFactor = AnalyzeDateTableCharacteristics(table);
        if (dateFactor != null)
        {
            factors.Add(dateFactor);
            categoryScores[dateFactor.SuggestedCategory] += dateFactor.Score;
        }

        // Determine final category based on highest score
        var bestCategory = categoryScores
            .OrderByDescending(kv => kv.Value)
            .First();

        classification.Category = bestCategory.Key;
        classification.ConfidenceScore = Math.Min(100, bestCategory.Value);
        classification.Factors = factors;
        classification.Reasoning = string.Join("; ", factors.Select(f => f.Evidence));

        // Update relationship counts properly
        var toCount = allRelationships.Count(r => r.ToTable?.Name == table.Name);
        var fromCount = allRelationships.Count(r => r.FromTable?.Name == table.Name);
        classification.IncomingRelationships = toCount;
        classification.OutgoingRelationships = fromCount;

        return classification;
    }

    public string GetTableTypeString(Table table, List<SingleColumnRelationship> allRelationships)
    {
        var classification = ClassifyTable(table, allRelationships);
        return classification.Category switch
        {
            TableCategory.Fact => "Fact",
            TableCategory.Dimension => "Dimension",
            TableCategory.Date => "Date",
            TableCategory.Bridge => "Bridge",
            TableCategory.Calculated => "Calculated (DAX)",
            TableCategory.Parameter => "Parameter",
            TableCategory.Configuration => "Configuration",
            TableCategory.Staging => "Staging/Raw",
            TableCategory.Archive => "Archive",
            _ => "Unknown"
        };
    }

    #region Analysis Methods

    /// <summary>
    /// Analyzes partition type to detect calculated tables
    /// </summary>
    private ClassificationFactor? AnalyzePartitionType(Table table)
    {
        if (table.Partitions.Count == 0)
            return null;

        foreach (var partition in table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
        {
            if (partition.Source is CalculatedPartitionSource)
            {
                return new ClassificationFactor
                {
                    FactorName = "Partition Type",
                    Score = 100,
                    Evidence = "DAX calculated table (CalculatedPartitionSource)",
                    SuggestedCategory = TableCategory.Calculated
                };
            }
        }

        return null;
    }

    /// <summary>
    /// Analyzes relationship directionality - the KEY classification signal
    /// 
    /// In Power BI relationships:
    /// - FromTable (many side) = has FK = typically FACT
    /// - ToTable (one side) = has PK = typically DIMENSION
    /// </summary>
    private ClassificationFactor? AnalyzeRelationships(Table table, List<SingleColumnRelationship> allRelationships)
    {
        // Count relationships where this table is on each side
        var toCount = allRelationships.Count(r => 
            string.Equals(r.ToTable?.Name, table.Name, StringComparison.OrdinalIgnoreCase));
        var fromCount = allRelationships.Count(r => 
            string.Equals(r.FromTable?.Name, table.Name, StringComparison.OrdinalIgnoreCase));

        // No relationships = likely staging/raw
        if (toCount == 0 && fromCount == 0)
        {
            return new ClassificationFactor
            {
                FactorName = "Relationship Analysis",
                Score = 40,
                Evidence = "No relationships (isolated table)",
                SuggestedCategory = TableCategory.Staging
            };
        }

        // Only ToTable (referenced by others, never references) = DIMENSION
        // This is the "one" side of relationships - has PK being referenced
        if (toCount > 0 && fromCount == 0)
        {
            return new ClassificationFactor
            {
                FactorName = "Relationship Analysis",
                Score = 70 + Math.Min(20, toCount * 5), // Higher score with more references
                Evidence = $"Referenced by {toCount} table(s), references 0 (dimension pattern)",
                SuggestedCategory = TableCategory.Dimension
            };
        }

        // Only FromTable (references others, never referenced) = FACT
        // This is the "many" side of relationships - has FKs
        if (fromCount > 0 && toCount == 0)
        {
            return new ClassificationFactor
            {
                FactorName = "Relationship Analysis",
                Score = 70 + Math.Min(20, fromCount * 5), // Higher score with more FKs
                Evidence = $"References {fromCount} table(s), referenced by 0 (fact pattern)",
                SuggestedCategory = TableCategory.Fact
            };
        }

        // Bridge pattern: exactly 2 relationships connecting two tables
        if (fromCount == 1 && toCount == 1)
        {
            return new ClassificationFactor
            {
                FactorName = "Relationship Analysis",
                Score = 50,
                Evidence = $"References 1, referenced by 1 (possible bridge pattern)",
                SuggestedCategory = TableCategory.Bridge
            };
        }

        // Mixed: both references and is referenced (common in complex models)
        // Use ratio to determine bias
        if (toCount > fromCount)
        {
            return new ClassificationFactor
            {
                FactorName = "Relationship Analysis",
                Score = 40,
                Evidence = $"References {fromCount}, referenced by {toCount} (leans dimension)",
                SuggestedCategory = TableCategory.Dimension
            };
        }
        else
        {
            return new ClassificationFactor
            {
                FactorName = "Relationship Analysis",
                Score = 40,
                Evidence = $"References {fromCount}, referenced by {toCount} (leans fact)",
                SuggestedCategory = TableCategory.Fact
            };
        }
    }

    /// <summary>
    /// Analyzes table name patterns for classification hints
    /// </summary>
    private ClassificationFactor? AnalyzeNamePatterns(string tableName)
    {
        var nameLower = tableName.ToLowerInvariant();

        // High confidence prefixes
        var prefixPatterns = new (string Pattern, TableCategory Category, int Score)[]
        {
            // Dimension patterns
            ("ref_", TableCategory.Dimension, 80),
            ("dim_", TableCategory.Dimension, 90),
            ("dim", TableCategory.Dimension, 60),
            ("lookup_", TableCategory.Dimension, 80),
            ("master_", TableCategory.Dimension, 70),
            ("reference_", TableCategory.Dimension, 80),
            
            // Fact patterns
            ("fact_", TableCategory.Fact, 90),
            ("fct_", TableCategory.Fact, 90),
            ("txn_", TableCategory.Fact, 80),
            ("transaction_", TableCategory.Fact, 80),
            
            // Bridge patterns
            ("bridge_", TableCategory.Bridge, 90),
            ("link_", TableCategory.Bridge, 75),
            ("junction_", TableCategory.Bridge, 85),
            ("xref_", TableCategory.Bridge, 80),
            
            // Staging/Raw patterns
            ("stg_", TableCategory.Staging, 85),
            ("staging_", TableCategory.Staging, 85),
            ("raw_", TableCategory.Staging, 80),
            ("src_", TableCategory.Staging, 75),
            ("source_", TableCategory.Staging, 75),
            
            // Configuration patterns
            ("refresh_", TableCategory.Configuration, 80),
            ("config_", TableCategory.Configuration, 85),
            ("settings_", TableCategory.Configuration, 80),
            ("metadata_", TableCategory.Configuration, 75),
            ("sys_", TableCategory.Configuration, 70),
            
            // Date patterns
            ("date", TableCategory.Date, 75),
            ("calendar", TableCategory.Date, 85),
            ("time_", TableCategory.Date, 70),
            ("localdate", TableCategory.Date, 80),
        };

        foreach (var (pattern, category, score) in prefixPatterns)
        {
            if (nameLower.StartsWith(pattern) || (pattern == "dim" && nameLower.StartsWith(pattern)))
            {
                return new ClassificationFactor
                {
                    FactorName = "Name Pattern",
                    Score = score,
                    Evidence = $"Name starts with '{pattern}' pattern",
                    SuggestedCategory = category
                };
            }
            // Check contains for patterns like "date", "calendar"
            if ((pattern == "date" || pattern == "calendar") && nameLower.Contains(pattern))
            {
                return new ClassificationFactor
                {
                    FactorName = "Name Pattern",
                    Score = score,
                    Evidence = $"Name contains '{pattern}'",
                    SuggestedCategory = category
                };
            }
        }

        // Suffix patterns
        var suffixPatterns = new (string Pattern, TableCategory Category, int Score)[]
        {
            // Archive patterns
            ("_old", TableCategory.Archive, 70),
            ("_archive", TableCategory.Archive, 85),
            ("_backup", TableCategory.Archive, 80),
            ("_deprecated", TableCategory.Archive, 90),
            ("_historical", TableCategory.Archive, 75),
            
            // Parameter patterns
            ("_parameter", TableCategory.Parameter, 90),
            ("_param", TableCategory.Parameter, 80),
            ("_whatif", TableCategory.Parameter, 85),
            
            // Dimension suffixes
            ("_dim", TableCategory.Dimension, 75),
            ("_lookup", TableCategory.Dimension, 75),
            ("_ref", TableCategory.Dimension, 65),
        };

        foreach (var (pattern, category, score) in suffixPatterns)
        {
            if (nameLower.EndsWith(pattern))
            {
                return new ClassificationFactor
                {
                    FactorName = "Name Pattern",
                    Score = score,
                    Evidence = $"Name ends with '{pattern}' pattern",
                    SuggestedCategory = category
                };
            }
        }

        // Special patterns for measures tables
        if (nameLower.Contains("measure") || nameLower == "dbi_measures")
        {
            return new ClassificationFactor
            {
                FactorName = "Name Pattern",
                Score = 80,
                Evidence = "Measures holder table pattern",
                SuggestedCategory = TableCategory.Calculated
            };
        }

        return null;
    }

    /// <summary>
    /// Analyzes column structure for classification hints
    /// </summary>
    private ClassificationFactor? AnalyzeColumnStructure(Table table)
    {
        var columns = table.Columns.Cast<Column>().ToList();
        if (!columns.Any())
            return null;

        var totalColumns = columns.Count;

        // Count column types
        var fkColumns = columns.Count(c =>
            c.Name.EndsWith("ID", StringComparison.OrdinalIgnoreCase) ||
            c.Name.EndsWith("Key", StringComparison.OrdinalIgnoreCase) ||
            c.Name.EndsWith("_id", StringComparison.OrdinalIgnoreCase) ||
            c.Name.EndsWith("_key", StringComparison.OrdinalIgnoreCase));

        var descriptiveColumns = columns.Count(c =>
            c.Name.Contains("Name", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Description", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Label", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Title", StringComparison.OrdinalIgnoreCase));

        var numericColumns = columns.Count(c =>
            c.Name.Contains("Amount", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Value", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Quantity", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Count", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Total", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Price", StringComparison.OrdinalIgnoreCase) ||
            c.Name.Contains("Cost", StringComparison.OrdinalIgnoreCase));

        var dateColumns = columns.Count(c =>
            c.DataType == DataType.DateTime ||
            c.Name.Contains("Date", StringComparison.OrdinalIgnoreCase));

        // High FK ratio with few descriptive columns = Fact or Bridge
        var fkRatio = (double)fkColumns / totalColumns;
        if (fkRatio > 0.5 && descriptiveColumns <= 1)
        {
            // Pure FK table = likely Bridge
            if (fkRatio > 0.8 && totalColumns <= 5)
            {
                return new ClassificationFactor
                {
                    FactorName = "Column Structure",
                    Score = 30,
                    Evidence = $"{fkColumns}/{totalColumns} FK columns ({fkRatio:P0}), {descriptiveColumns} descriptive - bridge pattern",
                    SuggestedCategory = TableCategory.Bridge
                };
            }
            // High FK with numeric columns = Fact
            if (numericColumns >= 2)
            {
                return new ClassificationFactor
                {
                    FactorName = "Column Structure",
                    Score = 25,
                    Evidence = $"{fkColumns} FKs + {numericColumns} numeric columns - fact pattern",
                    SuggestedCategory = TableCategory.Fact
                };
            }
        }

        // Has descriptive columns and few FKs = Dimension
        if (descriptiveColumns >= 2 && fkRatio < 0.3)
        {
            return new ClassificationFactor
            {
                FactorName = "Column Structure",
                Score = 25,
                Evidence = $"{descriptiveColumns} descriptive columns (Name/Description), few FKs - dimension pattern",
                SuggestedCategory = TableCategory.Dimension
            };
        }

        // Mostly date columns = Date table
        var dateRatio = (double)dateColumns / totalColumns;
        if (dateRatio > 0.4)
        {
            return new ClassificationFactor
            {
                FactorName = "Column Structure",
                Score = 30,
                Evidence = $"{dateColumns}/{totalColumns} date columns ({dateRatio:P0}) - date table pattern",
                SuggestedCategory = TableCategory.Date
            };
        }

        // Very few columns (1-2) = likely Parameter or Configuration
        if (totalColumns <= 2)
        {
            return new ClassificationFactor
            {
                FactorName = "Column Structure",
                Score = 20,
                Evidence = $"Only {totalColumns} column(s) - parameter/configuration pattern",
                SuggestedCategory = TableCategory.Parameter
            };
        }

        return null;
    }

    /// <summary>
    /// Analyzes characteristics specific to date/calendar tables
    /// </summary>
    private ClassificationFactor? AnalyzeDateTableCharacteristics(Table table)
    {
        var columns = table.Columns.Cast<Column>().ToList();
        
        // Check for typical date table columns
        var dateTableIndicators = new[]
        {
            "year", "month", "day", "quarter", "week", "weekday", "dayofweek",
            "monthname", "monthnum", "yearmonth", "fiscal", "calendar"
        };

        var matchCount = columns.Count(c =>
            dateTableIndicators.Any(ind => c.Name.Contains(ind, StringComparison.OrdinalIgnoreCase)));

        if (matchCount >= 3)
        {
            return new ClassificationFactor
            {
                FactorName = "Date Table Characteristics",
                Score = 60,
                Evidence = $"Has {matchCount} date-related columns (year, month, quarter, etc.)",
                SuggestedCategory = TableCategory.Date
            };
        }

        // Check if table is marked as date table in model
        if (table.DataCategory == "Time")
        {
            return new ClassificationFactor
            {
                FactorName = "Date Table Characteristics",
                Score = 100,
                Evidence = "Marked as Time/Date table in model properties",
                SuggestedCategory = TableCategory.Date
            };
        }

        return null;
    }

    #endregion
}

