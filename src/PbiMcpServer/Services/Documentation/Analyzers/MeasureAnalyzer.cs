using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Analyzes measures and generates measure candidates
/// Extracted from ModelGapAnalysisService.cs lines 140-252
/// </summary>
public class MeasureAnalyzer : IMeasureAnalyzer
{
    private readonly ILogger<MeasureAnalyzer>? _logger;

    public MeasureAnalyzer(ILogger<MeasureAnalyzer>? logger = null)
    {
        _logger = logger;
    }

    public Task<List<MeasureCandidate>> GenerateMeasureCandidatesAsync(
        Model model,
        List<TableAnalysis> tables,
        CancellationToken cancellationToken = default)
    {
        var result = GenerateMeasureCandidatesCore(model, tables);
        return Task.FromResult(result);
    }

    private List<MeasureCandidate> GenerateMeasureCandidatesCore(Model model, List<TableAnalysis> tables)
    {
        var candidates = new List<MeasureCandidate>();
        var allMeasures = model.Tables
            .Cast<Table>()
            .SelectMany(t => t.Measures.Cast<Measure>())
            .ToList();
        
        // Find fact tables (tables with many relationships)
        var factTables = tables
            .Where(t => model.Relationships.Count(r =>
                r.FromTable.Name == t.TableName || r.ToTable.Name == t.TableName) >= 2)
            .ToList();

        // Generate Phase 1 measures (Essential - Count, Sum)
        foreach (var factTable in factTables)
        {
            var table = model.Tables[factTable.TableName];
            if (table == null) continue;

            var existingMeasureNames = table.Measures
                .Cast<Measure>()
                .Select(m => m.Name.ToLowerInvariant())
                .ToHashSet();

            // Suggest COUNTROWS for fact tables
            var tableNamePascal = ToPascalCase(factTable.TableName);
            var countMeasureName = $"Total{tableNamePascal}Records";
            if (!existingMeasureNames.Contains(countMeasureName.ToLowerInvariant()) &&
                !existingMeasureNames.Any(m => m.Contains("count", StringComparison.OrdinalIgnoreCase)))
            {
                candidates.Add(new MeasureCandidate
                {
                    Name = countMeasureName,
                    SourceTable = factTable.TableName,
                    Type = "Count",
                    DaxPattern = $"COUNTROWS('{factTable.TableName}')",
                    Stakeholder = "Ops",
                    DecisionIntent = "Volume tracking",
                    Phase = 1,
                    Priority = "Essential"
                });
            }

            // Process columns based on their data type
            var allColumns = table.Columns
                .Cast<Column>()
                .Where(c => !string.IsNullOrWhiteSpace(c.Name) && !c.IsHidden)
                .OrderByDescending(c => c.IsKey ? 1 : 0)
                .Take(10)
                .ToList();

            foreach (var column in allColumns)
            {
                var columnNamePascal = ToPascalCase(column.Name);
                var measureName = string.Empty;
                var daxPattern = string.Empty;
                var measureType = string.Empty;
                var decisionIntent = string.Empty;

                // Check if column appears to be an identifier (even if numeric)
                var isIdentifierColumn = IsIdentifierColumn(column.Name);

                // Determine appropriate DAX pattern based on data type
                if (column.DataType == DataType.String || column.DataType == DataType.Variant || isIdentifierColumn)
                {
                    // For string columns or identifier-like columns, use DISTINCTCOUNT to count unique values
                    measureName = $"Distinct{columnNamePascal}";
                    daxPattern = $"DISTINCTCOUNT('{factTable.TableName}'[{column.Name}])";
                    measureType = "Distinct Count";
                    decisionIntent = "Unique value tracking";
                }
                else if (column.DataType == DataType.Double || column.DataType == DataType.Int64 || column.DataType == DataType.Decimal)
                {
                    // For numeric columns, use SUM
                    measureName = $"Total{columnNamePascal}";
                    daxPattern = $"SUM('{factTable.TableName}'[{column.Name}])";
                    measureType = "Sum";
                    decisionIntent = "Total aggregation";
                }
                else if (column.DataType == DataType.Boolean)
                {
                    // For boolean columns, use COUNT
                    measureName = $"Count{columnNamePascal}";
                    daxPattern = $"COUNT('{factTable.TableName}'[{column.Name}])";
                    measureType = "Count";
                    decisionIntent = "Boolean value counting";
                }
                else if (column.DataType == DataType.DateTime)
                {
                    // For datetime columns, use DISTINCTCOUNT
                    measureName = $"Distinct{columnNamePascal}";
                    daxPattern = $"DISTINCTCOUNT('{factTable.TableName}'[{column.Name}])";
                    measureType = "Distinct Count";
                    decisionIntent = "Unique date tracking";
                }
                else
                {
                    // Skip unsupported data types
                    continue;
                }

                // Check if measure already exists
                if (!existingMeasureNames.Contains(measureName.ToLowerInvariant()))
                {
                    candidates.Add(new MeasureCandidate
                    {
                        Name = measureName,
                        SourceTable = factTable.TableName,
                        Type = measureType,
                        DaxPattern = daxPattern,
                        Stakeholder = "Exec",
                        DecisionIntent = decisionIntent,
                        Phase = 1,
                        Priority = "Essential"
                    });
                }
            }
        }

        // Generate Phase 2 measures (KPI - Rates, Percentages)
        // TODO: Extract pharmaceutical-specific measures (TAMC, TYMC, endotoxin patterns)
        // TODO: Extract from existing measure generation logic

        // Generate Phase 3 measures (Time Intelligence - MTD, QTD, YTD)
        // TODO: Extract time intelligence measures

        // Generate Phase 4 measures (Operational - Cycle Time, Lead Time, SLA)
        // TODO: Extract operational measures

        // Generate Phase 5 measures (Composite - Trend detection, scores)
        // TODO: Extract composite measures

        return candidates;
    }

    public string CategorizeMeasure(Measure measure)
    {
        var expr = measure.Expression ?? "";
        var exprLower = expr.ToLowerInvariant();

        if (exprLower.Contains("countrows") || exprLower.Contains("count("))
            return "Count";
        if (exprLower.Contains("sum("))
            return "Sum";
        if (exprLower.Contains("divide(") || exprLower.Contains("/"))
            return "KPI";
        if (exprLower.Contains("totalmtd") || exprLower.Contains("totalytd") || exprLower.Contains("totalqtd"))
            return "Time Intelligence";
        if (exprLower.Contains("datediff") || exprLower.Contains("average"))
            return "Duration";
        
        return "Other";
    }

    public int CalculateDaxComplexity(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
            return 0;

        // Simple complexity calculation based on function count
        var functionCount = Regex.Matches(expression, @"\b[A-Z]+\s*\(").Count;
        var nestedLevel = expression.Count(c => c == '(') - expression.Count(c => c == ')');
        
        return functionCount + Math.Max(0, nestedLevel);
    }

    public string ExtractDaxPattern(string expression)
    {
        // Extracted from MarkdownDocumentationGenerator.cs lines 1082-1099
        if (string.IsNullOrWhiteSpace(expression))
            return "N/A";
        
        // Simplify DAX for readability
        var simplified = expression
            .Replace(" ", "")
            .Replace("\r\n", " ")
            .Replace("\n", " ")
            .Trim();
        
        // Take first 50 characters
        if (simplified.Length > 50)
            return simplified.Substring(0, 47) + "...";
        
        return simplified;
    }

    /// <summary>
    /// Determines if a column name suggests it's an identifier rather than a numeric value
    /// </summary>
    private bool IsIdentifierColumn(string columnName)
    {
        if (string.IsNullOrWhiteSpace(columnName))
            return false;

        var nameLower = columnName.ToLowerInvariant();
        
        // Common identifier patterns
        var identifierPatterns = new[]
        {
            "nr", "number", "id", "code", "key", "ref", "reference",
            "lot", "sample", "test", "result", "batch", "serial"
        };

        // Check if column name contains identifier keywords
        return identifierPatterns.Any(pattern => nameLower.Contains(pattern));
    }

    /// <summary>
    /// Converts a name to PascalCase format
    /// Handles snake_case, kebab-case, spaces, and mixed case
    /// </summary>
    private string ToPascalCase(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return string.Empty;

        // Remove common prefixes and suffixes
        name = name.Trim();

        // Split by common delimiters: underscore, hyphen, space, or camelCase boundaries
        var parts = Regex.Split(name, @"[_\s\-]+|(?<=[a-z])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])")
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .ToList();

        if (parts.Count == 0)
            return name;

        // Convert each part to PascalCase
        var result = new StringBuilder();
        foreach (var part in parts)
        {
            if (part.Length == 0) continue;
            
            // Capitalize first letter, lowercase the rest
            var firstChar = char.ToUpperInvariant(part[0]);
            var rest = part.Length > 1 ? part.Substring(1).ToLowerInvariant() : string.Empty;
            result.Append(firstChar).Append(rest);
        }

        return result.ToString();
    }
}
