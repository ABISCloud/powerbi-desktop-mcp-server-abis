using System.Text.RegularExpressions;

namespace PbiMcpServer.Services.Write;

public sealed class MValidationContext
{
    public string TableName { get; init; } = string.Empty;
    public bool AllowFactDimRefs { get; init; }
    public IReadOnlySet<string> ModelTableNames { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> SourceColumnsByRawTable { get; init; } =
        new Dictionary<string, IReadOnlyCollection<string>>(StringComparer.OrdinalIgnoreCase);
}

public sealed class AbisWriteRulesValidationResult
{
    public List<ValidationFinding> Errors { get; } = new();
    public List<ValidationFinding> Warnings { get; } = new();
}

public sealed partial class AbisWriteRulesValidator
{
    private static readonly Regex JoinKindLeftPattern = new(@"JoinKind\.Left(?!Outer)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex JoinKindRightPattern = new(@"JoinKind\.Right(?!Outer)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex FactModelRefPattern = new(@"\b(DIM_[A-Za-z0-9_]+|FACT_[A-Za-z0-9_]+|Bridge_[A-Za-z0-9_]+)\b", RegexOptions.Compiled);
    private static readonly Regex TableSelectColumnsPattern = new(@"Table\.SelectColumns\s*\(", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SurrogateKeyPattern = new(@"\b[A-Z]\w*Key\b", RegexOptions.Compiled);
    private static readonly Regex IdtKeyPattern = new(@"\bidt_[A-Za-z0-9_]+\b", RegexOptions.Compiled);
    private static readonly Regex RawTablePattern = new(@"\braw_[A-Za-z0-9_]+\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex TableQuotedRefPattern = new(@"#""([^""]+)""", RegexOptions.Compiled);
    private static readonly Regex ColumnTokenPattern = new(@"#?""?([A-Za-z_][A-Za-z0-9_]*)""?\s*=", RegexOptions.Compiled);

    public AbisWriteRulesValidationResult ValidateM(string mExpression, MValidationContext context)
    {
        var result = new AbisWriteRulesValidationResult();

        if (string.IsNullOrWhiteSpace(mExpression))
        {
            result.Errors.Add(new ValidationFinding
            {
                Rule = "MV-0",
                Severity = "error",
                Message = "M expression cannot be empty.",
                Suggestion = "Provide a non-empty M expression."
            });
            return result;
        }

        if (JoinKindLeftPattern.IsMatch(mExpression))
        {
            result.Errors.Add(new ValidationFinding
            {
                Rule = "MV-1",
                Severity = "error",
                Message = "JoinKind.Left is not allowed.",
                Suggestion = "Use JoinKind.LeftOuter."
            });
        }

        if (JoinKindRightPattern.IsMatch(mExpression))
        {
            result.Errors.Add(new ValidationFinding
            {
                Rule = "MV-2",
                Severity = "error",
                Message = "JoinKind.Right is not allowed.",
                Suggestion = "Use JoinKind.RightOuter."
            });
        }

        if (context.TableName.StartsWith("FACT_", StringComparison.OrdinalIgnoreCase) && !context.AllowFactDimRefs)
        {
            var forbiddenRefs = FactModelRefPattern
                .Matches(mExpression)
                .Select(m => m.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (forbiddenRefs.Count > 0)
            {
                result.Errors.Add(new ValidationFinding
                {
                    Rule = "MV-3",
                    Severity = "error",
                    Message = $"FACT table M references in-model tables: {string.Join(", ", forbiddenRefs)}.",
                    Suggestion = "Reproduce key derivation from raw_* source inside the FACT query."
                });
            }
        }

        if (context.TableName.StartsWith("FACT_", StringComparison.OrdinalIgnoreCase) &&
            TableSelectColumnsPattern.IsMatch(mExpression) &&
            RawTablePattern.IsMatch(mExpression))
        {
            result.Errors.Add(new ValidationFinding
            {
                Rule = "MV-4",
                Severity = "error",
                Message = "FACT_* query derived from raw_* cannot call Table.SelectColumns (PQ_011).",
                Suggestion = "Keep all raw_* source columns in FACT M logic."
            });
        }

        var surrogateMatches = SurrogateKeyPattern.Matches(mExpression)
            .Select(m => m.Value)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(v => !v.StartsWith("idt_", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (surrogateMatches.Count > 0)
        {
            result.Errors.Add(new ValidationFinding
            {
                Rule = "MV-5",
                Severity = "error",
                Message = $"Surrogate keys use *Key naming: {string.Join(", ", surrogateMatches)} (NAMING_004).",
                Suggestion = "Use idt_ prefix for surrogate key columns."
            });
        }

        if (context.TableName.StartsWith("FACT_", StringComparison.OrdinalIgnoreCase))
        {
            var rawRefs = RawTablePattern.Matches(mExpression)
                .Select(m => m.Value)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var rawRef in rawRefs)
            {
                if (!context.SourceColumnsByRawTable.TryGetValue(rawRef, out var expectedColumns) || expectedColumns.Count == 0)
                {
                    continue;
                }

                var missing = expectedColumns
                    .Where(col => !Regex.IsMatch(mExpression, $@"\b{Regex.Escape(col)}\b", RegexOptions.IgnoreCase))
                    .ToList();
                if (missing.Count > 0)
                {
                    result.Warnings.Add(new ValidationFinding
                    {
                        Rule = "MV-6",
                        Severity = "warning",
                        Message = $"FACT query appears to omit raw source columns from {rawRef}: {string.Join(", ", missing.Take(10))}.",
                        Suggestion = "Retain all raw_* columns in FACT build path (PLAN_001)."
                    });
                }
            }
        }

        if (context.TableName.StartsWith("DIM_", StringComparison.OrdinalIgnoreCase) &&
            !IdtKeyPattern.IsMatch(mExpression))
        {
            result.Warnings.Add(new ValidationFinding
            {
                Rule = "MV-7",
                Severity = "warning",
                Message = "DIM query does not include an idt_* surrogate key.",
                Suggestion = "Add idt_ key column for dimensional joins."
            });
        }

        var modelTableNames = context.ModelTableNames;
        if (modelTableNames.Count > 0)
        {
            var quotedRefs = TableQuotedRefPattern.Matches(mExpression).Select(m => m.Groups[1].Value);
            var tokenRefs = ColumnTokenPattern.Matches(mExpression).Select(m => m.Groups[1].Value);
            var allRefs = quotedRefs.Concat(tokenRefs)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(r => r.StartsWith("DIM_", StringComparison.OrdinalIgnoreCase) ||
                            r.StartsWith("FACT_", StringComparison.OrdinalIgnoreCase) ||
                            r.StartsWith("Bridge_", StringComparison.OrdinalIgnoreCase));

            foreach (var modelRef in allRefs)
            {
                if (!modelTableNames.Contains(modelRef))
                {
                    result.Warnings.Add(new ValidationFinding
                    {
                        Rule = "MV-8",
                        Severity = "warning",
                        Message = $"M expression references table '{modelRef}' that is not present in current model state.",
                        Suggestion = "Verify table naming/state with pbi_read scope:'tables'."
                    });
                }
            }
        }

        return result;
    }
}
