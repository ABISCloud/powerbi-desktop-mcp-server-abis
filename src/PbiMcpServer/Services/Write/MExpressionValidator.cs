using System.Text.RegularExpressions;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Validates Power Query M expressions for syntax, structure, and common error patterns.
/// </summary>
public class MExpressionValidator
{
    private readonly FileLogger? _logger;

    public MExpressionValidator(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Validates an M expression with the specified options.
    /// </summary>
    public MExpressionValidationResult Validate(string expression, ValidationOptions options)
    {
        var result = new MExpressionValidationResult
        {
            Errors = new List<ValidationError>(),
            Warnings = new List<ValidationWarning>()
        };

        if (string.IsNullOrWhiteSpace(expression))
        {
            result.Errors.Add(new ValidationError
            {
                Type = "empty_expression",
                Message = "M expression is empty or null"
            });
            result.IsValid = false;
            return result;
        }

        // Syntax validation
        if (options.CheckSyntax)
        {
            ValidateSyntax(expression, result);
        }

        // Structure validation
        if (options.CheckStructure)
        {
            ValidateStructure(expression, result);
        }

        // Field reference validation
        if (options.CheckFieldReferences)
        {
            ValidateFieldReferences(expression, result);
        }

        // Type safety checks
        if (options.CheckTypes)
        {
            ValidateTypeSafety(expression, result);
        }

        // Additional warnings
        CheckForWarnings(expression, result);

        result.IsValid = result.Errors.Count == 0;
        return result;
    }

    private void ValidateSyntax(string expression, MExpressionValidationResult result)
    {
        // Check balanced brackets
        var bracketBalance = CheckBracketBalance(expression);
        if (!bracketBalance.IsBalanced)
        {
            result.Errors.Add(new ValidationError
            {
                Type = "syntax_error",
                Message = $"Unbalanced brackets: {bracketBalance.OpenCount} open, {bracketBalance.CloseCount} close"
            });
        }

        // Check balanced parentheses
        var parenBalance = CheckParenthesesBalance(expression);
        if (!parenBalance.IsBalanced)
        {
            result.Errors.Add(new ValidationError
            {
                Type = "syntax_error",
                Message = $"Unbalanced parentheses: {parenBalance.OpenCount} open, {parenBalance.CloseCount} close"
            });
        }

        // Check balanced quotes (simple check - doesn't handle escaped quotes)
        var quoteBalance = CheckQuoteBalance(expression);
        if (!quoteBalance.IsBalanced)
        {
            result.Warnings.Add(new ValidationWarning
            {
                Type = "quote_balance_warning",
                Message = $"Possible unbalanced quotes: {quoteBalance.OpenCount} open, {quoteBalance.CloseCount} close (may be false positive due to escaped quotes)"
            });
        }
    }

    private void ValidateStructure(string expression, MExpressionValidationResult result)
    {
        var hasLet = expression.Contains("let", StringComparison.OrdinalIgnoreCase);
        var hasIn = expression.Contains("in", StringComparison.OrdinalIgnoreCase);

        if (!hasLet || !hasIn)
        {
            result.Errors.Add(new ValidationError
            {
                Type = "structure_error",
                Message = "Missing let...in structure",
                Suggestion = "M expressions should follow the pattern: let ... in ..."
            });
        }

        // Check if there's content after 'in'
        var inIndex = expression.LastIndexOf("in", StringComparison.OrdinalIgnoreCase);
        if (inIndex >= 0)
        {
            var afterIn = expression.Substring(inIndex + 2).Trim();
            if (string.IsNullOrWhiteSpace(afterIn))
            {
                result.Errors.Add(new ValidationError
                {
                    Type = "structure_error",
                    Message = "Missing final step after 'in' keyword"
                });
            }
        }

        // Build structure info
        result.Structure = new MExpressionStructure
        {
            HasLetIn = hasLet && hasIn,
            HasFinalStep = inIndex >= 0 && !string.IsNullOrWhiteSpace(expression.Substring(inIndex + 2).Trim()),
            StepCount = CountSteps(expression),
            UsesTableFunctions = Regex.IsMatch(expression, @"Table\.\w+", RegexOptions.IgnoreCase)
        };
    }

    private void ValidateFieldReferences(string expression, MExpressionValidationResult result)
    {
        // Pattern: Field self-reference in record constructor
        // Pattern: each [Field1 = value, Field2 = [Field1]]
        var selfRefPattern = new Regex(
            @"each\s*\[[^\]]*(\w+)\s*=[^,\]]*,\s*[^\]]*\[\1\]",
            RegexOptions.IgnoreCase | RegexOptions.Multiline);

        var selfRefMatches = selfRefPattern.Matches(expression);
        var totalSelfRefCount = 0;

        foreach (Match match in selfRefMatches)
        {
            totalSelfRefCount++;
            var fieldName = match.Groups[1].Value;
            var matchStart = match.Index;
            var matchEnd = match.Index + match.Length;

            // Check if this self-reference is within a List.Generate context
            // Find the nearest List.Generate before this match
            var beforeMatch = expression.Substring(0, matchStart);
            var listGenerateMatch = new Regex(@"List\.Generate\s*\(", RegexOptions.IgnoreCase | RegexOptions.Singleline)
                .Matches(beforeMatch);
            
            bool isInListGenerate = false;
            if (listGenerateMatch.Count > 0)
            {
                // Find the matching closing parenthesis for the most recent List.Generate
                var lastListGenStart = listGenerateMatch[listGenerateMatch.Count - 1].Index;
                var afterListGenStart = expression.Substring(lastListGenStart);
                var parenDepth = 0;
                int listGenEnd = -1;
                
                for (int i = 0; i < afterListGenStart.Length; i++)
                {
                    if (afterListGenStart[i] == '(') parenDepth++;
                    if (afterListGenStart[i] == ')')
                    {
                        parenDepth--;
                        if (parenDepth == 0)
                        {
                            listGenEnd = lastListGenStart + i;
                            break;
                        }
                    }
                }
                
                // Check if the self-reference match is within the List.Generate block
                if (listGenEnd > matchStart && lastListGenStart < matchStart)
                {
                    isInListGenerate = true;
                }
            }

            if (isInListGenerate)
            {
                result.Errors.Add(new ValidationError
                {
                    Type = "field_self_reference",
                    Message = $"Field '{fieldName}' self-reference in List.Generate record",
                    Pattern = $"List.Generate(...{match.Value}...)",
                    Suggestion = "Use nested let expression in List.Generate transform function"
                });
            }
            else
            {
                result.Errors.Add(new ValidationError
                {
                    Type = "field_self_reference",
                    Message = $"Field '{fieldName}' is referenced within its own record definition",
                    Pattern = match.Value,
                    Suggestion = "Use nested let expression instead: each let Field1 = value, Field2 = Field1 in [Field1 = Field1, Field2 = Field2]"
                });
            }
        }

        // Build safety checks
        result.SafetyChecks = new SafetyChecks
        {
            NoFieldSelfReferences = totalSelfRefCount == 0
        };
    }

    private void ValidateTypeSafety(string expression, MExpressionValidationResult result)
    {
        var hasTypeConversions = expression.Contains("Table.TransformColumnTypes", StringComparison.OrdinalIgnoreCase);
        
        if (result.SafetyChecks == null)
            result.SafetyChecks = new SafetyChecks();

        result.SafetyChecks.HasTypeConversions = hasTypeConversions;

        if (!hasTypeConversions)
        {
            result.Warnings.Add(new ValidationWarning
            {
                Type = "missing_type_conversion",
                Message = "Missing final Table.TransformColumnTypes step - types may be inferred incorrectly"
            });
        }

        // Check for null handling in divisions
        var divisionPattern = new Regex(@"\[(\w+)\]\s*/\s*\[(\w+)\]", RegexOptions.IgnoreCase);
        var divisions = divisionPattern.Matches(expression);
        
        bool hasNullHandling = false;
        foreach (Match division in divisions)
        {
            var denominator = division.Groups[2].Value;
            // Check if there's null/zero handling before this division
            var contextBefore = expression.Substring(0, division.Index);
            if (contextBefore.Contains($"if", StringComparison.OrdinalIgnoreCase) &&
                (contextBefore.Contains($"[{denominator}] = null", StringComparison.OrdinalIgnoreCase) ||
                 contextBefore.Contains($"[{denominator}] = 0", StringComparison.OrdinalIgnoreCase)))
            {
                hasNullHandling = true;
                break;
            }
        }

        result.SafetyChecks.HasNullHandling = hasNullHandling || divisions.Count == 0;

        if (!result.SafetyChecks.HasNullHandling && divisions.Count > 0)
        {
            result.Warnings.Add(new ValidationWarning
            {
                Type = "missing_null_handling",
                Message = "Division operations detected without null/zero checks - may fail at runtime"
            });
        }
    }

    private void CheckForWarnings(string expression, MExpressionValidationResult result)
    {
        // Random values warning
        if (expression.Contains("Number.Random()", StringComparison.OrdinalIgnoreCase))
        {
            result.Warnings.Add(new ValidationWarning
            {
                Type = "random_values",
                Message = "Expression uses Number.Random() - data will change on every refresh"
            });
        }

        // Large expression warning
        if (expression.Length > 100000)
        {
            result.Warnings.Add(new ValidationWarning
            {
                Type = "large_expression",
                Message = $"Expression is very large ({expression.Length} chars) - may impact performance"
            });
        }

        // Missing comments warning (heuristic)
        if (expression.Length > 500 && !expression.Contains("//"))
        {
            result.Warnings.Add(new ValidationWarning
            {
                Type = "missing_comments",
                Message = "Large expression without comments - consider adding documentation"
            });
        }
    }

    private BracketBalance CheckBracketBalance(string expression)
    {
        int openCount = 0;
        int closeCount = 0;

        foreach (char c in expression)
        {
            if (c == '[') openCount++;
            if (c == ']') closeCount++;
        }

        return new BracketBalance
        {
            OpenCount = openCount,
            CloseCount = closeCount,
            IsBalanced = openCount == closeCount
        };
    }

    private BracketBalance CheckParenthesesBalance(string expression)
    {
        int openCount = 0;
        int closeCount = 0;

        foreach (char c in expression)
        {
            if (c == '(') openCount++;
            if (c == ')') closeCount++;
        }

        return new BracketBalance
        {
            OpenCount = openCount,
            CloseCount = closeCount,
            IsBalanced = openCount == closeCount
        };
    }

    private BracketBalance CheckQuoteBalance(string expression)
    {
        int openCount = 0;
        int closeCount = 0;
        bool inString = false;
        bool escaped = false;

        foreach (char c in expression)
        {
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (c == '\\')
            {
                escaped = true;
                continue;
            }

            if (c == '"')
            {
                if (inString)
                    closeCount++;
                else
                    openCount++;
                inString = !inString;
            }
        }

        return new BracketBalance
        {
            OpenCount = openCount,
            CloseCount = closeCount,
            IsBalanced = openCount == closeCount && !inString
        };
    }

    private int CountSteps(string expression)
    {
        // Count lines that look like step definitions (name = ...)
        var stepPattern = new Regex(@"^\s*\w+\s*=", RegexOptions.Multiline);
        return stepPattern.Matches(expression).Count;
    }

    private class BracketBalance
    {
        public int OpenCount { get; set; }
        public int CloseCount { get; set; }
        public bool IsBalanced { get; set; }
    }
}



