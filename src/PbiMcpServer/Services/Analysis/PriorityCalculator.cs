using System.Text.RegularExpressions;

namespace PbiMcpServer.Services.Analysis;

/// <summary>
/// Calculates priority scores for tables, columns, and measures.
/// Weights are configurable and validated.
/// </summary>
public class PriorityCalculator
{
    private readonly PriorityWeights _weights;
    
    public PriorityCalculator(PriorityWeights? weights = null)
    {
        _weights = weights ?? PriorityWeights.Default;
        ValidateWeights(_weights);
    }
    
    /// <summary>
    /// Calculate priority for a table (0-100 scale).
    /// Higher priority = more important to document.
    /// </summary>
    public PriorityScore CalculateTablePriority(TableAnalysisContext context)
    {
        var breakdown = new PriorityBreakdown();
        
        // 1. Column Score (0-20): More columns = higher priority
        //    Rationale: Tables with many columns have more to document
        var columnScore = NormalizeScore(
            context.ColumnCount,
            minValue: 0,
            maxValue: _weights.ColumnCountMax,
            weight: _weights.ColumnWeight);
        breakdown.Add("Columns", columnScore, $"{context.ColumnCount} columns");
        
        // 2. Measure Score (0-25): Tables with measures are fact tables
        //    Rationale: Fact tables are central to the model
        var measureScore = context.MeasureCount > 0
            ? NormalizeScore(
                context.MeasureCount,
                minValue: 0,
                maxValue: _weights.MeasureCountMax,
                weight: _weights.MeasureWeight)
            : 0;
        breakdown.Add("Measures", measureScore, $"{context.MeasureCount} measures");
        
        // 3. Relationship Score (0-30): More relationships = more central
        //    Rationale: Hub tables are critical for understanding the model
        var relationshipScore = NormalizeScore(
            context.RelationshipCount,
            minValue: 0,
            maxValue: _weights.RelationshipCountMax,
            weight: _weights.RelationshipWeight);
        breakdown.Add("Relationships", relationshipScore, $"{context.RelationshipCount} relationships");
        
        // 4. Row Count Score (0-15): Larger tables may need more attention
        //    Rationale: Large fact tables often need performance documentation
        var rowScore = context.EstimatedRowCount.HasValue
            ? NormalizeScore(
                Math.Log10(Math.Max(1, context.EstimatedRowCount.Value)),
                minValue: 0,
                maxValue: Math.Log10(_weights.RowCountMax),
                weight: _weights.RowCountWeight)
            : 0;
        if (context.EstimatedRowCount.HasValue)
        {
            breakdown.Add("RowCount", rowScore, $"~{context.EstimatedRowCount:N0} rows");
        }
        
        // 5. Reference Score (0-10): Is this table referenced in reports?
        //    Rationale: Actively used tables need better documentation
        var referenceScore = context.IsReferencedInReports
            ? _weights.ReferencedBonus
            : 0;
        if (context.IsReferencedInReports)
        {
            breakdown.Add("Referenced", referenceScore, "Used in reports");
        }
        
        // Calculate total
        var totalScore = Math.Min(100, 
            columnScore + measureScore + relationshipScore + rowScore + referenceScore);
        
        return new PriorityScore
        {
            Score = (int)Math.Round(totalScore),
            Breakdown = breakdown,
            Rationale = GenerateRationale(context, breakdown)
        };
    }
    
    /// <summary>
    /// Calculate priority for a column (0-100 scale).
    /// </summary>
    public PriorityScore CalculateColumnPriority(ColumnAnalysisContext context)
    {
        var breakdown = new PriorityBreakdown();
        
        // 1. Key Column Bonus (0-30): Key columns are critical
        var keyScore = context.IsKey ? _weights.KeyColumnBonus : 0;
        if (context.IsKey)
        {
            breakdown.Add("KeyColumn", keyScore, "Primary/Foreign key");
        }
        
        // 2. Relationship Participation (0-25): Used in relationships
        var relationshipScore = context.RelationshipCount > 0
            ? NormalizeScore(
                context.RelationshipCount,
                minValue: 0,
                maxValue: 5,
                weight: 25)
            : 0;
        if (context.RelationshipCount > 0)
        {
            breakdown.Add("Relationships", relationshipScore, $"In {context.RelationshipCount} relationship(s)");
        }
        
        // 3. Used in Measures (0-20): Referenced in DAX
        var measureRefScore = context.ReferencedInMeasureCount > 0
            ? NormalizeScore(
                context.ReferencedInMeasureCount,
                minValue: 0,
                maxValue: 10,
                weight: 20)
            : 0;
        if (context.ReferencedInMeasureCount > 0)
        {
            breakdown.Add("MeasureRefs", measureRefScore, $"In {context.ReferencedInMeasureCount} measure(s)");
        }
        
        // 4. Data Type Complexity (0-15): Complex types need more explanation
        var typeScore = context.DataType switch
        {
            "DateTime" => 15,
            "Decimal" or "Currency" => 12,
            "Double" => 10,
            "Int64" => 5,
            "String" => 3,
            "Boolean" => 2,
            _ => 1
        };
        breakdown.Add("DataType", typeScore, context.DataType);
        
        // 5. Name Complexity (0-10): Cryptic names need explanation
        var nameScore = CalculateNameComplexityScore(context.ColumnName);
        breakdown.Add("NameComplexity", nameScore, GetNameComplexityReason(context.ColumnName));
        
        var totalScore = Math.Min(100,
            keyScore + relationshipScore + measureRefScore + typeScore + nameScore);
        
        return new PriorityScore
        {
            Score = (int)Math.Round(totalScore),
            Breakdown = breakdown,
            Rationale = GenerateColumnRationale(context, breakdown)
        };
    }
    
    /// <summary>
    /// Calculate priority for a measure (0-100 scale).
    /// </summary>
    public PriorityScore CalculateMeasurePriority(MeasureAnalysisContext context)
    {
        var breakdown = new PriorityBreakdown();
        
        // 1. Expression Complexity (0-40): Complex measures need documentation
        var complexityScore = CalculateExpressionComplexity(context.Expression);
        breakdown.Add("Complexity", complexityScore, GetComplexityReason(context.Expression));
        
        // 2. Referenced by Other Measures (0-25): Base measures are critical
        var refScore = context.ReferencedByMeasureCount > 0
            ? NormalizeScore(
                context.ReferencedByMeasureCount,
                minValue: 0,
                maxValue: 10,
                weight: 25)
            : 0;
        if (context.ReferencedByMeasureCount > 0)
        {
            breakdown.Add("References", refScore, $"Used by {context.ReferencedByMeasureCount} measure(s)");
        }
        
        // 3. Used in Reports (0-20): Actively used measures
        var reportScore = context.UsedInReportCount > 0
            ? NormalizeScore(
                context.UsedInReportCount,
                minValue: 0,
                maxValue: 10,
                weight: 20)
            : 0;
        if (context.UsedInReportCount > 0)
        {
            breakdown.Add("Reports", reportScore, $"In {context.UsedInReportCount} report(s)");
        }
        
        // 4. Display Folder (0-15): Measures in display folders are organized
        var folderScore = !string.IsNullOrEmpty(context.DisplayFolder) ? 0 : 15;
        if (string.IsNullOrEmpty(context.DisplayFolder))
        {
            breakdown.Add("NoFolder", folderScore, "Not in display folder");
        }
        
        var totalScore = Math.Min(100,
            complexityScore + refScore + reportScore + folderScore);
        
        return new PriorityScore
        {
            Score = (int)Math.Round(totalScore),
            Breakdown = breakdown,
            Rationale = GenerateMeasureRationale(context, breakdown)
        };
    }
    
    private double NormalizeScore(double value, double minValue, double maxValue, double weight)
    {
        if (maxValue <= minValue) return 0;
        var normalized = Math.Max(0, Math.Min(1, (value - minValue) / (maxValue - minValue)));
        return normalized * weight;
    }
    
    private double CalculateNameComplexityScore(string name)
    {
        // Cryptic names need more documentation
        if (string.IsNullOrEmpty(name)) return 10;
        
        var score = 0.0;
        
        // Short cryptic names (e.g., "id", "dt", "amt")
        if (name.Length <= 3) score += 5;
        
        // All caps (e.g., "CUSTOMERID")
        if (name == name.ToUpperInvariant() && name.Length > 3) score += 3;
        
        // Contains numbers without context (e.g., "Field1")
        if (Regex.IsMatch(name, @"\d+$")) score += 2;
        
        // Underscores suggest database naming (may need business context)
        if (name.Contains('_')) score += 1;
        
        return Math.Min(10, score);
    }
    
    private string GetNameComplexityReason(string name)
    {
        if (name.Length <= 3) return "Short/cryptic name";
        if (name == name.ToUpperInvariant()) return "ALL CAPS name";
        if (name.Contains('_')) return "Database-style name";
        return "Standard name";
    }
    
    private double CalculateExpressionComplexity(string? expression)
    {
        if (string.IsNullOrEmpty(expression)) return 0;
        
        var score = 0.0;
        var upper = expression.ToUpperInvariant();
        
        // Length-based complexity
        score += Math.Min(15, expression.Length / 100.0 * 15);
        
        // Function complexity
        var complexFunctions = new[] { "CALCULATE", "SUMX", "AVERAGEX", "FILTER", "ALL", "ALLEXCEPT", "EARLIER", "VAR" };
        foreach (var func in complexFunctions)
        {
            if (upper.Contains(func))
            {
                score += 3;
            }
        }
        
        // Nesting (count parentheses depth)
        var maxDepth = 0;
        var currentDepth = 0;
        foreach (var c in expression)
        {
            if (c == '(') currentDepth++;
            if (c == ')') currentDepth--;
            maxDepth = Math.Max(maxDepth, currentDepth);
        }
        score += Math.Min(10, maxDepth * 2);
        
        return Math.Min(40, score);
    }
    
    private string GetComplexityReason(string? expression)
    {
        if (string.IsNullOrEmpty(expression)) return "No expression";
        if (expression.Length < 50) return "Simple expression";
        if (expression.Length < 200) return "Moderate complexity";
        return "Complex expression";
    }
    
    private string GenerateRationale(TableAnalysisContext context, PriorityBreakdown breakdown)
    {
        var parts = new List<string>();
        
        if (context.MeasureCount > 0)
            parts.Add($"fact table with {context.MeasureCount} measures");
        
        if (context.RelationshipCount >= 3)
            parts.Add($"hub table ({context.RelationshipCount} relationships)");
        
        if (context.ColumnCount >= 20)
            parts.Add($"wide table ({context.ColumnCount} columns)");
        
        if (context.IsReferencedInReports)
            parts.Add("actively used in reports");
        
        if (parts.Count == 0)
            return "Standard dimension table";
        
        return string.Join(", ", parts);
    }
    
    private string GenerateColumnRationale(ColumnAnalysisContext context, PriorityBreakdown breakdown)
    {
        var parts = new List<string>();
        
        if (context.IsKey) parts.Add("key column");
        if (context.RelationshipCount > 0) parts.Add("relationship column");
        if (context.ReferencedInMeasureCount > 0) parts.Add($"used in {context.ReferencedInMeasureCount} measures");
        
        return parts.Count > 0 ? string.Join(", ", parts) : "Standard column";
    }
    
    private string GenerateMeasureRationale(MeasureAnalysisContext context, PriorityBreakdown breakdown)
    {
        var parts = new List<string>();
        
        if (context.ReferencedByMeasureCount > 0) parts.Add("base measure");
        if (context.UsedInReportCount > 0) parts.Add("actively used");
        if (string.IsNullOrEmpty(context.DisplayFolder)) parts.Add("not organized");
        
        return parts.Count > 0 ? string.Join(", ", parts) : "Standard measure";
    }
    
    private void ValidateWeights(PriorityWeights weights)
    {
        var totalMax = weights.ColumnWeight + weights.MeasureWeight + 
                       weights.RelationshipWeight + weights.RowCountWeight + 
                       weights.ReferencedBonus;
        
        if (totalMax > 100)
        {
            throw new ArgumentException(
                $"Total weight sum ({totalMax}) exceeds 100. Adjust weights.");
        }
    }
}

/// <summary>
/// Configurable weights for priority calculation.
/// </summary>
public class PriorityWeights
{
    public static PriorityWeights Default => new()
    {
        ColumnWeight = 20,
        ColumnCountMax = 100,
        MeasureWeight = 25,
        MeasureCountMax = 20,
        RelationshipWeight = 30,
        RelationshipCountMax = 10,
        RowCountWeight = 15,
        RowCountMax = 10_000_000,
        ReferencedBonus = 10,
        KeyColumnBonus = 30
    };
    
    public double ColumnWeight { get; init; }
    public int ColumnCountMax { get; init; }
    
    public double MeasureWeight { get; init; }
    public int MeasureCountMax { get; init; }
    
    public double RelationshipWeight { get; init; }
    public int RelationshipCountMax { get; init; }
    
    public double RowCountWeight { get; init; }
    public long RowCountMax { get; init; }
    
    public double ReferencedBonus { get; init; }
    public double KeyColumnBonus { get; init; }
}

/// <summary>
/// Priority score with breakdown and rationale.
/// </summary>
public class PriorityScore
{
    public int Score { get; init; }
    public PriorityBreakdown Breakdown { get; init; } = new();
    public string Rationale { get; init; } = string.Empty;
}

/// <summary>
/// Breakdown of priority score components.
/// </summary>
public class PriorityBreakdown
{
    private readonly List<(string Name, double Score, string Reason)> _components = new();
    
    public void Add(string name, double score, string reason)
    {
        _components.Add((name, score, reason));
    }
    
    public IReadOnlyList<(string Name, double Score, string Reason)> Components => _components;
    
    public override string ToString()
    {
        return string.Join(" + ", _components.Select(c => $"{c.Name}:{c.Score:F0}"));
    }
}

/// <summary>
/// Context for table priority calculation.
/// </summary>
public class TableAnalysisContext
{
    public string TableName { get; init; } = string.Empty;
    public int ColumnCount { get; init; }
    public int MeasureCount { get; init; }
    public int RelationshipCount { get; init; }
    public long? EstimatedRowCount { get; init; }
    public bool IsReferencedInReports { get; init; }
}

/// <summary>
/// Context for column priority calculation.
/// </summary>
public class ColumnAnalysisContext
{
    public string TableName { get; init; } = string.Empty;
    public string ColumnName { get; init; } = string.Empty;
    public string DataType { get; init; } = string.Empty;
    public bool IsKey { get; init; }
    public int RelationshipCount { get; init; }
    public int ReferencedInMeasureCount { get; init; }
}

/// <summary>
/// Context for measure priority calculation.
/// </summary>
public class MeasureAnalysisContext
{
    public string MeasureName { get; init; } = string.Empty;
    public string TableName { get; init; } = string.Empty;
    public string? Expression { get; init; }
    public string? DisplayFolder { get; init; }
    public int ReferencedByMeasureCount { get; init; }
    public int UsedInReportCount { get; init; }
}

