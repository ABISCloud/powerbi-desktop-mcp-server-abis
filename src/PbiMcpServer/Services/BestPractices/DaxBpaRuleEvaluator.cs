using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.BestPractices;

namespace PbiMcpServer.Services.BestPractices;

/// <summary>
/// Evaluates a subset of Microsoft BPA rules (microsoft/Analysis-Services BPARules.json)
/// natively against a live Tabular Object Model without requiring external tooling.
///
/// Rules that depend on VertiPaq annotation data (GetAnnotation("Vertipaq_*")) are skipped
/// and reported in SkippedRuleIds. All other evaluable rules produce BpaViolation entries
/// with the official rule ID, name, category, and severity from the bundled BPARules.json.
///
/// Scoring:
///   Start at 100. Each violation deducts points based on severity:
///   Sev 1 → 0.5 pts each (cap 3), Sev 2 → 2 pts each (cap 10),
///   Sev 3 → 5 pts each (cap 15), Sev 4 → 10 pts each (cap 20), Sev 5 → 20 pts (cap 25).
///   Final score is clamped to [0, 100].
/// </summary>
public sealed class DaxBpaRuleEvaluator
{
    public async Task<BpaEvaluationResult> EvaluateAsync(
        Database database,
        IReadOnlyList<DaxBpaRule> allRules,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(allRules);

        var ruleMap = allRules.ToDictionary(r => r.Id, StringComparer.OrdinalIgnoreCase);
        var violations = new List<BpaViolation>();
        var skippedRuleIds = new List<string>();
        int rulesEvaluated = 0;

        var model = database.Model;

        // ── helpers ──────────────────────────────────────────────────────────────
        static bool IsCalculatedTable(Table t) =>
            t.Partitions.Count > 0 &&
            t.Partitions[0].SourceType == PartitionSourceType.Calculated;

        BpaViolation Violation(string ruleId, string objectType, string objectName)
        {
            var rule = ruleMap.TryGetValue(ruleId, out var r) ? r : new DaxBpaRule
            {
                Id = ruleId, Name = ruleId, Category = "General", Severity = 2
            };
            return new BpaViolation
            {
                RuleId = rule.Id,
                RuleName = rule.Name,
                Category = rule.Category,
                Severity = rule.Severity,
                ObjectType = objectType,
                ObjectName = objectName,
                Description = rule.Description
            };
        }

        void Skip(string ruleId) => skippedRuleIds.Add(ruleId);

        // ── 1. Model-level rules ──────────────────────────────────────────────────

        // MODEL_SHOULD_HAVE_A_DATE_TABLE
        rulesEvaluated++;
        if (!model.Tables.Any(t =>
                t.DataCategory?.Equals("Time", StringComparison.OrdinalIgnoreCase) == true &&
                t.Columns.Any(c => c.IsKey && c.DataType == DataType.DateTime)))
        {
            violations.Add(Violation("MODEL_SHOULD_HAVE_A_DATE_TABLE", "Model", model.Name));
        }

        // REDUCE_NUMBER_OF_CALCULATED_COLUMNS
        rulesEvaluated++;
        int calcColCount = model.Tables.SelectMany(t => t.Columns)
            .Count(c => c.Type == ColumnType.Calculated);
        if (calcColCount > 5)
            violations.Add(Violation("REDUCE_NUMBER_OF_CALCULATED_COLUMNS", "Model", model.Name));

        // AVOID_EXCESSIVE_BI-DIRECTIONAL_OR_MANY-TO-MANY_RELATIONSHIPS
        rulesEvaluated++;
        int relCount = model.Relationships.Count;
        if (relCount > 0)
        {
            int bidiOrManyMany = model.Relationships.Cast<SingleColumnRelationship>().Count(r =>
                r.CrossFilteringBehavior == CrossFilteringBehavior.BothDirections ||
                (r.FromCardinality == RelationshipEndCardinality.Many &&
                 r.ToCardinality == RelationshipEndCardinality.Many));
            if ((double)bidiOrManyMany / relCount > 0.3)
                violations.Add(Violation("AVOID_EXCESSIVE_BI-DIRECTIONAL_OR_MANY-TO-MANY_RELATIONSHIPS", "Model", model.Name));
        }

        // ── 2. Table-level rules ──────────────────────────────────────────────────
        foreach (var table in model.Tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var tableName = table.Name;

            // REMOVE_AUTO-DATE_TABLE
            rulesEvaluated++;
            if (tableName.StartsWith("DateTableTemplate_", StringComparison.OrdinalIgnoreCase) ||
                tableName.StartsWith("LocalDateTable_", StringComparison.OrdinalIgnoreCase))
                violations.Add(Violation("REMOVE_AUTO-DATE_TABLE", "Table", tableName));

            // DATE/CALENDAR_TABLES_SHOULD_BE_MARKED_AS_A_DATE_TABLE
            rulesEvaluated++;
            if ((tableName.Contains("date", StringComparison.OrdinalIgnoreCase) ||
                 tableName.Contains("calendar", StringComparison.OrdinalIgnoreCase)) &&
                (table.DataCategory?.Equals("Time", StringComparison.OrdinalIgnoreCase) != true ||
                 !table.Columns.Any(c => c.IsKey && c.DataType == DataType.DateTime)))
                violations.Add(Violation("DATE/CALENDAR_TABLES_SHOULD_BE_MARKED_AS_A_DATE_TABLE", "Table", tableName));

            // REDUCE_USAGE_OF_CALCULATED_TABLES
            rulesEvaluated++;
            bool isCalcTable = IsCalculatedTable(table);
            if (isCalcTable &&
                !tableName.StartsWith("DateTableTemplate_", StringComparison.OrdinalIgnoreCase) &&
                !tableName.StartsWith("LocalDateTable_", StringComparison.OrdinalIgnoreCase))
                violations.Add(Violation("REDUCE_USAGE_OF_CALCULATED_TABLES", "CalculatedTable", tableName));

            // ENSURE_TABLES_HAVE_RELATIONSHIPS
            rulesEvaluated++;
            bool hasRelationship = model.Relationships.Cast<SingleColumnRelationship>().Any(r =>
                r.FromTable.Name == tableName || r.ToTable.Name == tableName);
            if (!hasRelationship && !isCalcTable)
                violations.Add(Violation("ENSURE_TABLES_HAVE_RELATIONSHIPS", "Table", tableName));

            // TRIM_OBJECT_NAMES (table)
            rulesEvaluated++;
            if (tableName.StartsWith(' ') || tableName.EndsWith(' '))
                violations.Add(Violation("TRIM_OBJECT_NAMES", "Table", tableName));

            // SPECIAL_CHARS_IN_OBJECT_NAMES (table)
            rulesEvaluated++;
            if (tableName.Contains('\t') || tableName.Contains('\n') || tableName.Contains('\r'))
                violations.Add(Violation("SPECIAL_CHARS_IN_OBJECT_NAMES", "Table", tableName));

            // OBJECTS_WITH_NO_DESCRIPTION (table)
            rulesEvaluated++;
            if (!table.IsHidden && string.IsNullOrWhiteSpace(table.Description))
                violations.Add(Violation("OBJECTS_WITH_NO_DESCRIPTION", "Table", tableName));

            // UNPIVOT_PIVOTED_(MONTH)_DATA
            rulesEvaluated++;
            var numericDataTypes = new[] { DataType.Int64, DataType.Decimal, DataType.Double };
            bool hasJan = table.Columns.Any(c => c.Name.Contains("Jan", StringComparison.OrdinalIgnoreCase) && numericDataTypes.Contains(c.DataType));
            bool hasFeb = table.Columns.Any(c => c.Name.Contains("Feb", StringComparison.OrdinalIgnoreCase) && numericDataTypes.Contains(c.DataType));
            bool hasMar = table.Columns.Any(c => c.Name.Contains("Mar", StringComparison.OrdinalIgnoreCase) && numericDataTypes.Contains(c.DataType));
            if (hasJan && hasFeb && hasMar)
                violations.Add(Violation("UNPIVOT_PIVOTED_(MONTH)_DATA", "Table", tableName));

            // PARTITION: MINIMIZE_POWER_QUERY_TRANSFORMATIONS
            rulesEvaluated++;
            foreach (var partition in table.Partitions)
            {
                if (partition.SourceType == PartitionSourceType.M)
                {
                    var query = ((MPartitionSource)partition.Source).Expression ?? string.Empty;
                    if (query.Contains("Table.Combine(") || query.Contains("Table.Join(") ||
                        query.Contains("Table.NestedJoin(") || query.Contains("Table.AddColumn(") ||
                        query.Contains("Table.Group(") || query.Contains("Table.Sort(") ||
                        query.Contains("Table.Pivot(") || query.Contains("Table.Unpivot(") ||
                        query.Contains("Table.UnpivotOtherColumns(") || query.Contains("Table.Distinct(") ||
                        query.Contains("Value.NativeQuery") || query.Contains("OleDb.Query") ||
                        query.Contains("Odbc.Query"))
                    {
                        violations.Add(Violation("MINIMIZE_POWER_QUERY_TRANSFORMATIONS", "Partition",
                            $"{tableName} / {partition.Name}"));
                    }
                }
            }
        }

        // ── 3. Column-level rules ─────────────────────────────────────────────────
        var allColumns = model.Tables.SelectMany(t => t.Columns).ToList();
        var allRelationships = model.Relationships.Cast<SingleColumnRelationship>().ToList();

        foreach (var col in allColumns)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var objName = $"{col.Table.Name}[{col.Name}]";

            // AVOID_FLOATING_POINT_DATA_TYPES
            rulesEvaluated++;
            if (col.DataType == DataType.Double)
                violations.Add(Violation("AVOID_FLOATING_POINT_DATA_TYPES", "Column", objName));

            // DATA_COLUMNS_MUST_HAVE_A_SOURCE_COLUMN
            if (col.Type == ColumnType.Data)
            {
                rulesEvaluated++;
                if (string.IsNullOrWhiteSpace(((DataColumn)col).SourceColumn))
                    violations.Add(Violation("DATA_COLUMNS_MUST_HAVE_A_SOURCE_COLUMN", "DataColumn", objName));
            }

            // NUMERIC_COLUMN_SUMMARIZE_BY - numeric visible columns should have SummarizeBy = None
            rulesEvaluated++;
            if ((col.DataType == DataType.Int64 || col.DataType == DataType.Decimal || col.DataType == DataType.Double)
                && col.SummarizeBy != AggregateFunction.None
                && !col.IsHidden && !col.Table.IsHidden)
                violations.Add(Violation("NUMERIC_COLUMN_SUMMARIZE_BY", "Column", objName));

            // TRIM_OBJECT_NAMES (column)
            rulesEvaluated++;
            if (col.Name.StartsWith(' ') || col.Name.EndsWith(' '))
                violations.Add(Violation("TRIM_OBJECT_NAMES", "Column", objName));

            // SPECIAL_CHARS_IN_OBJECT_NAMES (column)
            rulesEvaluated++;
            if (col.Name.Contains('\t') || col.Name.Contains('\n') || col.Name.Contains('\r'))
                violations.Add(Violation("SPECIAL_CHARS_IN_OBJECT_NAMES", "Column", objName));

            // OBJECTS_WITH_NO_DESCRIPTION (column)
            rulesEvaluated++;
            if (!col.IsHidden && !col.Table.IsHidden && string.IsNullOrWhiteSpace(col.Description))
                violations.Add(Violation("OBJECTS_WITH_NO_DESCRIPTION", "Column", objName));

            // HIDE_FOREIGN_KEYS - from-side relationship columns should be hidden
            rulesEvaluated++;
            bool isForeignKey = allRelationships.Any(r =>
                r.FromTable.Name == col.Table.Name &&
                r.FromColumn.Name == col.Name &&
                r.FromCardinality == RelationshipEndCardinality.Many);
            if (isForeignKey && !col.IsHidden)
                violations.Add(Violation("HIDE_FOREIGN_KEYS", "Column", objName));

            // RELATIONSHIP_COLUMNS_SHOULD_BE_OF_INTEGER_DATA_TYPE
            rulesEvaluated++;
            bool usedInRelationship = allRelationships.Any(r =>
                (r.FromTable.Name == col.Table.Name && r.FromColumn.Name == col.Name) ||
                (r.ToTable.Name == col.Table.Name && r.ToColumn.Name == col.Name));
            if (usedInRelationship && col.DataType != DataType.Int64)
                violations.Add(Violation("RELATIONSHIP_COLUMNS_SHOULD_BE_OF_INTEGER_DATA_TYPE", "Column", objName));

            // MONTH_(AS_A_STRING)_MUST_BE_SORTED
            rulesEvaluated++;
            if (col.Name.Contains("MONTH", StringComparison.OrdinalIgnoreCase) &&
                !col.Name.Contains("MONTHS", StringComparison.OrdinalIgnoreCase) &&
                col.DataType == DataType.String &&
                col.SortByColumn == null)
                violations.Add(Violation("MONTH_(AS_A_STRING)_MUST_BE_SORTED", "Column", objName));

            // FORMAT_FLAG_COLUMNS_AS_YES/NO_VALUE_STRINGS
            rulesEvaluated++;
            if (((col.Name.StartsWith("Is", StringComparison.OrdinalIgnoreCase) && col.DataType == DataType.Int64) ||
                 (col.Name.EndsWith(" Flag", StringComparison.OrdinalIgnoreCase) && col.DataType != DataType.String))
                && !col.IsHidden && !col.Table.IsHidden)
                violations.Add(Violation("FORMAT_FLAG_COLUMNS_AS_YES/NO_VALUE_STRINGS", "Column", objName));

            // MARK_PRIMARY_KEYS - to-side relationship column should be marked IsKey
            rulesEvaluated++;
            bool isPrimaryKey = allRelationships.Any(r =>
                r.ToTable.Name == col.Table.Name &&
                r.ToColumn.Name == col.Name &&
                r.ToCardinality == RelationshipEndCardinality.One);
            if (isPrimaryKey && !col.IsKey &&
                col.Table.DataCategory?.Equals("Time", StringComparison.OrdinalIgnoreCase) != true)
                violations.Add(Violation("MARK_PRIMARY_KEYS", "Column", objName));

            // Calculated column: REDUCE_USAGE_OF_CALCULATED_COLUMNS_THAT_USE_THE_RELATED_FUNCTION
            if (col.Type == ColumnType.Calculated)
            {
                rulesEvaluated++;
                var expr = ((CalculatedColumn)col).Expression ?? string.Empty;
                if (Regex.IsMatch(expr, @"(?i)RELATED\s*\("))
                    violations.Add(Violation("REDUCE_USAGE_OF_CALCULATED_COLUMNS_THAT_USE_THE_RELATED_FUNCTION", "CalculatedColumn", objName));
            }
        }

        // ── 4. Measure-level rules ────────────────────────────────────────────────
        var allMeasures = model.Tables.SelectMany(t => t.Measures).ToList();
        var measureExpressions = allMeasures
            .ToDictionary(m => m.Name, m => (m.Expression ?? string.Empty).Replace(" ", "").Replace("\n", "").Replace("\r", "").Replace("\t", ""),
                StringComparer.OrdinalIgnoreCase);

        foreach (var measure in allMeasures)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var objName = $"{measure.Table.Name}[{measure.Name}]";
            var expr = measure.Expression ?? string.Empty;

            // EXPRESSION_RELIANT_OBJECTS_MUST_HAVE_AN_EXPRESSION
            rulesEvaluated++;
            if (string.IsNullOrWhiteSpace(expr))
                violations.Add(Violation("EXPRESSION_RELIANT_OBJECTS_MUST_HAVE_AN_EXPRESSION", "Measure", objName));

            // PROVIDE_FORMAT_STRING_FOR_MEASURES
            rulesEvaluated++;
            if (!measure.IsHidden && !measure.Table.IsHidden && string.IsNullOrWhiteSpace(measure.FormatString))
                violations.Add(Violation("PROVIDE_FORMAT_STRING_FOR_MEASURES", "Measure", objName));

            // TRIM_OBJECT_NAMES (measure)
            rulesEvaluated++;
            if (measure.Name.StartsWith(' ') || measure.Name.EndsWith(' '))
                violations.Add(Violation("TRIM_OBJECT_NAMES", "Measure", objName));

            // OBJECTS_WITH_NO_DESCRIPTION (measure)
            rulesEvaluated++;
            if (!measure.IsHidden && !measure.Table.IsHidden && string.IsNullOrWhiteSpace(measure.Description))
                violations.Add(Violation("OBJECTS_WITH_NO_DESCRIPTION", "Measure", objName));

            // USE_THE_DIVIDE_FUNCTION_FOR_DIVISION
            rulesEvaluated++;
            if (Regex.IsMatch(expr, @"\]\s*\/(?!\/|[\*])") || Regex.IsMatch(expr, @"\)\s*\/(?!\/|[\*])"))
                violations.Add(Violation("USE_THE_DIVIDE_FUNCTION_FOR_DIVISION", "Measure", objName));

            // AVOID_USING_THE_IFERROR_FUNCTION
            rulesEvaluated++;
            if (Regex.IsMatch(expr, @"(?i)IFERROR\s*\("))
                violations.Add(Violation("AVOID_USING_THE_IFERROR_FUNCTION", "Measure", objName));

            // USE_THE_TREATAS_FUNCTION_INSTEAD_OF_INTERSECT
            rulesEvaluated++;
            if (Regex.IsMatch(expr, @"(?i)INTERSECT\s*\("))
                violations.Add(Violation("USE_THE_TREATAS_FUNCTION_INSTEAD_OF_INTERSECT", "Measure", objName));

            // EVALUATEANDLOG_SHOULD_NOT_BE_USED_IN_PRODUCTION_MODELS
            rulesEvaluated++;
            if (Regex.IsMatch(expr, @"(?i)EVALUATEANDLOG\s*\("))
                violations.Add(Violation("EVALUATEANDLOG_SHOULD_NOT_BE_USED_IN_PRODUCTION_MODELS", "Measure", objName));

            // AVOID_DUPLICATE_MEASURES
            rulesEvaluated++;
            var normalizedExpr = expr.Replace(" ", "").Replace("\n", "").Replace("\r", "").Replace("\t", "");
            if (!string.IsNullOrWhiteSpace(normalizedExpr) &&
                measureExpressions.Any(kv =>
                    !string.Equals(kv.Key, measure.Name, StringComparison.OrdinalIgnoreCase) &&
                    kv.Value == normalizedExpr))
                violations.Add(Violation("AVOID_DUPLICATE_MEASURES", "Measure", objName));

            // FILTER_COLUMN_VALUES
            rulesEvaluated++;
            if (Regex.IsMatch(expr, @"(?i)CALCULATE\s*\(\s*[^,]+,\s*(?i)FILTER\s*\(\s*'*[A-Za-z0-9 _]+'*\s*,\s*'*[A-Za-z0-9 _]+'*\[[A-Za-z0-9 _]+\]") ||
                Regex.IsMatch(expr, @"(?i)CALCULATETABLE\s*\([^,]*,\s*(?i)FILTER\s*\(\s*'*[A-Za-z0-9 _]+'*,\s*'*[A-Za-z0-9 _]+'*\[[A-Za-z0-9 _]+\]"))
                violations.Add(Violation("FILTER_COLUMN_VALUES", "Measure", objName));
        }

        // ── 5. Relationship-level rules ───────────────────────────────────────────
        foreach (var rel in allRelationships)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relName = $"{rel.FromTable.Name}[{rel.FromColumn.Name}] → {rel.ToTable.Name}[{rel.ToColumn.Name}]";

            // MANY-TO-MANY_RELATIONSHIPS_SHOULD_BE_SINGLE-DIRECTION
            rulesEvaluated++;
            if (rel.FromCardinality == RelationshipEndCardinality.Many &&
                rel.ToCardinality == RelationshipEndCardinality.Many &&
                rel.CrossFilteringBehavior == CrossFilteringBehavior.BothDirections)
                violations.Add(Violation("MANY-TO-MANY_RELATIONSHIPS_SHOULD_BE_SINGLE-DIRECTION", "Relationship", relName));

            // RELATIONSHIP_COLUMNS_SAME_DATA_TYPE
            rulesEvaluated++;
            if (rel.FromColumn.DataType != rel.ToColumn.DataType)
                violations.Add(Violation("RELATIONSHIP_COLUMNS_SAME_DATA_TYPE", "Relationship", relName));
        }

        // ── 6. Mark annotation-dependent rules as skipped ─────────────────────────
        var annotationDependentRules = new[]
        {
            "AVOID_BI-DIRECTIONAL_RELATIONSHIPS_AGAINST_HIGH-CARDINALITY_COLUMNS",
            "REDUCE_USAGE_OF_LONG-LENGTH_COLUMNS_WITH_HIGH_CARDINALITY",
            "SPLIT_DATE_AND_TIME",
            "LARGE_TABLES_SHOULD_BE_PARTITIONED",
            "FIX_REFERENTIAL_INTEGRITY_VIOLATIONS"
        };
        foreach (var id in annotationDependentRules)
            Skip(id);

        // ── 7. Compute numeric quality score ─────────────────────────────────────
        static (double deductionPerViolation, double maxDeduction) SeverityWeights(int severity) => severity switch
        {
            1 => (0.5, 3),
            2 => (2.0, 10),
            3 => (5.0, 15),
            4 => (10.0, 20),
            _ => (20.0, 25) // 5
        };

        double totalDeduction = 0;
        foreach (var group in violations.GroupBy(v => v.RuleId))
        {
            var firstViolation = group.First();
            var (deductionEach, maxDed) = SeverityWeights(firstViolation.Severity);
            totalDeduction += Math.Min(group.Count() * deductionEach, maxDed);
        }

        int score = (int)Math.Round(Math.Max(0, 100 - totalDeduction));

        string grade = score switch
        {
            >= 90 => "A",
            >= 80 => "B",
            >= 70 => "C",
            >= 60 => "D",
            _ => "F"
        };

        var violationsByCategory = violations
            .GroupBy(v => v.Category)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyList<BpaViolation>)g.OrderByDescending(v => v.Severity).ToList());

        return new BpaEvaluationResult
        {
            QualityScore = score,
            Grade = grade,
            TotalViolations = violations.Count,
            RulesEvaluated = rulesEvaluated,
            RulesSkipped = skippedRuleIds.Count,
            Violations = violations.OrderByDescending(v => v.Severity).ThenBy(v => v.Category).ToList(),
            ViolationsByCategory = violationsByCategory,
            SkippedRuleIds = skippedRuleIds
        };
    }
}
