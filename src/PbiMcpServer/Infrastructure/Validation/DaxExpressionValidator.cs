using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.ErrorHandling;

namespace PbiMcpServer.Infrastructure.Validation;

/// <summary>
/// Validates DAX expressions for syntax correctness
/// Supports both syntactic validation and TOM-based semantic validation
/// </summary>
public class DaxExpressionValidator
{
    /// <summary>
    /// Validates a DAX expression using basic syntactic checks only
    /// TOM is the authority for semantic validation - this method only checks basic syntax
    /// 
    /// Key Principle: Regex validation cannot handle nested function calls properly.
    /// This method only validates:
    /// - Balanced parentheses, brackets, and braces
    /// - Balanced quotes
    /// - Expression length
    /// 
    /// All function-specific validation (DATE, CALENDAR, DATATABLE, etc.) is handled by TOM.
    /// </summary>
    /// <param name="expression">The DAX expression to validate</param>
    /// <returns>Validation result with errors and warnings</returns>
    public DaxValidationResult Validate(string expression)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(expression))
        {
            errors.Add("DAX expression cannot be empty");
            return new DaxValidationResult(false, errors, warnings);
        }

        // Check expression length
        if (expression.Length > 10000)
        {
            errors.Add("DAX expression is too long (max 10000 characters)");
        }

        // Validate balanced parentheses, brackets, and braces
        ValidateBalancedDelimiters(expression, errors);

        // Validate balanced quotes
        ValidateBalancedQuotes(expression, errors);

        // NOTE: All function-specific validation removed (DATATABLE, CALENDAR, DATE, etc.)
        // Regex validation cannot handle nested function calls properly (e.g., CALENDAR(DATE(...), DATE(...)))
        // TOM is the authority for semantic validation - it will catch actual syntax errors during ValidateWithTom
        // This fixes the bug where valid nested functions were incorrectly rejected by regex patterns

        return new DaxValidationResult(errors.Count == 0, errors, warnings);
    }

    /// <summary>
    /// Matches double-quoted DAX string literals so bracket-like text inside them is ignored.
    /// </summary>
    private static readonly Regex StringLiteralPattern = new("\"[^\"]*\"", RegexOptions.Compiled);

    /// <summary>
    /// Matches a bracketed reference with an optional table qualifier.
    /// Quoted qualifiers ('Table Name'[Col]) may have whitespace before the bracket;
    /// unquoted qualifiers (Table[Col]) must be adjacent to the bracket, otherwise a
    /// preceding keyword (e.g. "RETURN [Measure]") would be mistaken for a table name.
    /// </summary>
    private static readonly Regex ReferencePattern = new(
        @"(?:'(?<qtable>[^']+)'\s*|(?<table>[\p{L}_][\p{L}\p{Nd}_]*))?\[(?<member>[^\]]+)\]",
        RegexOptions.Compiled);

    /// <summary>
    /// Column names produced by table functions rather than the model catalog
    /// (GENERATESERIES -> [Value], CALENDAR/CALENDARAUTO -> [Date]).
    /// </summary>
    private static readonly HashSet<string> VirtualColumnNames =
        new(new[] { "Value", "Date" }, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Validates lightweight DAX references before TOM submit.
    /// Checks empty expression, table references, and bare measure/column references against known model state.
    /// TOM remains the authority for semantic validation; this pre-check only reports references
    /// that are provably absent from the model catalog.
    /// </summary>
    public DaxValidationResult ValidateReferences(
        string expression,
        IReadOnlySet<string> knownTables,
        IReadOnlySet<string> knownMeasures,
        IReadOnlySet<string>? knownColumns = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(expression))
        {
            errors.Add("DAX expression cannot be empty");
            return new DaxValidationResult(false, errors, warnings);
        }

        var sanitized = StringLiteralPattern.Replace(expression, m => new string(' ', m.Length));

        foreach (Match match in ReferencePattern.Matches(sanitized))
        {
            var member = match.Groups["member"].Value;
            if (string.IsNullOrWhiteSpace(member))
            {
                continue;
            }

            var quotedTable = match.Groups["qtable"];
            var bareTable = match.Groups["table"];

            if (quotedTable.Success || bareTable.Success)
            {
                var tableName = quotedTable.Success ? quotedTable.Value : bareTable.Value;
                if (!knownTables.Contains(tableName))
                {
                    errors.Add($"Table reference '{tableName}' does not exist in the current model.");
                    continue;
                }

                // Table-qualified member: a column or a measure hosted on that table.
                if (knownColumns != null && !knownColumns.Contains(member) && !knownMeasures.Contains(member))
                {
                    errors.Add($"Column reference '{tableName}'[{member}] does not exist in the current model.");
                }
                continue;
            }

            // Bare [X]: a measure, a row-context column, or a virtual column from a table function.
            if (knownMeasures.Contains(member) || VirtualColumnNames.Contains(member))
            {
                continue;
            }

            if (knownColumns != null && knownColumns.Contains(member))
            {
                continue;
            }

            errors.Add($"Measure reference '[{member}]' does not exist in the current model.");
        }

        return new DaxValidationResult(errors.Count == 0, errors.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), warnings);
    }

    /// <summary>
    /// Validates ABIS rules for calculated table expressions
    /// Returns a validation result with warnings/errors for rule violations
    /// </summary>
    /// <param name="expression">The DAX table expression to validate</param>
    /// <returns>Validation result with ABIS rule violations</returns>
    public DaxValidationResult ValidateAbisRulesForTableExpression(string expression)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(expression))
        {
            return new DaxValidationResult(true, errors, warnings);
        }

        var trimmedExpression = expression.Trim();

        // ABIS Rule: Calculated table expressions must NOT contain EVALUATE keyword
        // This is a high-impact rule - EVALUATE causes errors when saving calculated tables
        if (trimmedExpression.StartsWith("EVALUATE", StringComparison.OrdinalIgnoreCase))
        {
            warnings.Add("ABIS Rule Violation: Calculated table expressions must not contain 'EVALUATE' keyword. The expression will be automatically fixed by removing EVALUATE.");
        }

        return new DaxValidationResult(true, errors, warnings);
    }

    /// <summary>
    /// Fixes ABIS rule violations in a calculated table expression
    /// Currently fixes: Removes EVALUATE keyword if present
    /// </summary>
    /// <param name="expression">The DAX table expression to fix</param>
    /// <returns>The fixed expression</returns>
    public string FixAbisRuleViolations(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return expression;
        }

        var trimmedExpression = expression.Trim();

        // Fix: Remove EVALUATE keyword if present (ABIS rule)
        if (trimmedExpression.StartsWith("EVALUATE", StringComparison.OrdinalIgnoreCase))
        {
            var fixedExpression = trimmedExpression.Substring(8).TrimStart(); // Remove "EVALUATE" and leading whitespace
            return fixedExpression;
        }

        return expression;
    }

    /// <summary>
    /// Validates that parentheses, brackets, and braces are balanced
    /// </summary>
    private void ValidateBalancedDelimiters(string expression, List<string> errors)
    {
        int parenCount = 0;
        int bracketCount = 0;
        int braceCount = 0;
        bool inString = false;
        char stringChar = '\0';

        for (int i = 0; i < expression.Length; i++)
        {
            char c = expression[i];

            // Track string boundaries (ignore delimiters inside strings)
            if ((c == '"' || c == '\'') && (i == 0 || expression[i - 1] != '\\'))
            {
                if (!inString)
                {
                    inString = true;
                    stringChar = c;
                }
                else if (c == stringChar)
                {
                    inString = false;
                    stringChar = '\0';
                }
                continue;
            }

            if (inString)
                continue;

            switch (c)
            {
                case '(':
                    parenCount++;
                    break;
                case ')':
                    parenCount--;
                    if (parenCount < 0)
                        errors.Add($"Unmatched closing parenthesis at position {i}");
                    break;
                case '[':
                    bracketCount++;
                    break;
                case ']':
                    bracketCount--;
                    if (bracketCount < 0)
                        errors.Add($"Unmatched closing bracket at position {i}");
                    break;
                case '{':
                    braceCount++;
                    break;
                case '}':
                    braceCount--;
                    if (braceCount < 0)
                        errors.Add($"Unmatched closing brace at position {i}");
                    break;
            }
        }

        if (parenCount > 0)
            errors.Add($"{parenCount} unclosed parenthesis");
        if (parenCount < 0)
            errors.Add($"{Math.Abs(parenCount)} unmatched closing parenthesis");

        if (bracketCount > 0)
            errors.Add($"{bracketCount} unclosed bracket");
        if (bracketCount < 0)
            errors.Add($"{Math.Abs(bracketCount)} unmatched closing bracket");

        if (braceCount > 0)
            errors.Add($"{braceCount} unclosed brace");
        if (braceCount < 0)
            errors.Add($"{Math.Abs(braceCount)} unmatched closing brace");
    }

    /// <summary>
    /// Validates that quotes are balanced
    /// </summary>
    private void ValidateBalancedQuotes(string expression, List<string> errors)
    {
        int singleQuotes = 0;
        int doubleQuotes = 0;
        bool escaped = false;

        for (int i = 0; i < expression.Length; i++)
        {
            if (escaped)
            {
                escaped = false;
                continue;
            }

            if (expression[i] == '\\')
            {
                escaped = true;
                continue;
            }

            if (expression[i] == '\'')
                singleQuotes++;
            else if (expression[i] == '"')
                doubleQuotes++;
        }

        if (singleQuotes % 2 != 0)
            errors.Add("Unbalanced single quotes detected");

        if (doubleQuotes % 2 != 0)
            errors.Add("Unbalanced double quotes detected");
    }

    /// <summary>
    /// Validates DATATABLE syntax
    /// </summary>
    private void ValidateDataTableSyntax(string expression, List<string> errors)
    {
        // Check for proper DATATABLE structure: DATATABLE("Col1", Type, "Col2", Type, {...})
        var dataTableMatch = Regex.Match(expression, @"DATATABLE\s*\(", RegexOptions.IgnoreCase);
        if (!dataTableMatch.Success)
        {
            errors.Add("DATATABLE keyword found but syntax is invalid");
            return;
        }

        // Check that DATATABLE has column definitions followed by row data
        // Pattern: DATATABLE("Col1", Type, "Col2", Type, {rows})
        var dataTablePattern = @"DATATABLE\s*\(\s*([^)]+)\s*\)";
        var match = Regex.Match(expression, dataTablePattern, RegexOptions.IgnoreCase);
        if (match.Success)
        {
            var content = match.Groups[1].Value;
            
            // Check that we have at least one column definition
            var columnDefPattern = @"""([^""]+)""\s*,\s*([A-Z_]+)";
            var columnMatches = Regex.Matches(content, columnDefPattern, RegexOptions.IgnoreCase);
            
            if (columnMatches.Count == 0)
            {
                errors.Add("DATATABLE must have at least one column definition in format: \"ColumnName\", DataType");
            }

            // Check that row data is present (should have braces)
            if (!content.Contains('{') || !content.Contains('}'))
            {
                errors.Add("DATATABLE must include row data in braces: { {row1}, {row2} }");
            }
        }
    }

    /// <summary>
    /// Validates CALENDAR/ADDCOLUMNS syntax
    /// </summary>
    private void ValidateGeneratedTableSyntax(string expression, List<string> errors)
    {
        // Check for ADDCOLUMNS structure
        if (expression.Contains("ADDCOLUMNS", StringComparison.OrdinalIgnoreCase))
        {
            var addColumnsMatch = Regex.Match(expression, @"ADDCOLUMNS\s*\(", RegexOptions.IgnoreCase);
            if (!addColumnsMatch.Success)
            {
                errors.Add("ADDCOLUMNS keyword found but syntax is invalid");
            }
        }

        // Check for CALENDAR structure
        if (expression.Contains("CALENDAR", StringComparison.OrdinalIgnoreCase))
        {
            var calendarMatch = Regex.Match(expression, @"CALENDAR\s*\([^)]+\)", RegexOptions.IgnoreCase);
            if (!calendarMatch.Success)
            {
                errors.Add("CALENDAR function must have two date parameters: CALENDAR(startDate, endDate)");
            }
        }

        // Check for GENERATESERIES structure
        if (expression.Contains("GENERATESERIES", StringComparison.OrdinalIgnoreCase))
        {
            var generateSeriesMatch = Regex.Match(expression, @"GENERATESERIES\s*\([^)]+\)", RegexOptions.IgnoreCase);
            if (!generateSeriesMatch.Success)
            {
                errors.Add("GENERATESERIES function must have parameters: GENERATESERIES(start, end, increment)");
            }
        }
    }

    /// <summary>
    /// Validates EVALUATE syntax
    /// </summary>
    private void ValidateEvaluateSyntax(string expression, List<string> errors)
    {
        // EVALUATE should be followed by a table expression
        var evaluateMatch = Regex.Match(expression, @"EVALUATE\s+", RegexOptions.IgnoreCase);
        if (evaluateMatch.Success)
        {
            var afterEvaluate = expression.Substring(evaluateMatch.Index + evaluateMatch.Length).Trim();
            if (string.IsNullOrWhiteSpace(afterEvaluate))
            {
                errors.Add("EVALUATE must be followed by a table expression");
            }
        }
    }

    /// <summary>
    /// Validates function calls for common issues
    /// </summary>
    private void ValidateFunctionCalls(string expression, List<string> errors, List<string> warnings)
    {
        // Check for invalid FORMAT usage with dates
        // FORMAT([Date], "0") is invalid - "0" is numeric format, not date format
        // Pattern: FORMAT(..., "...") where format string is numeric-only
        var formatPattern = @"FORMAT\s*\(\s*([^,]+)\s*,\s*""([^""]+)""\s*\)";
        var formatMatches = Regex.Matches(expression, formatPattern, RegexOptions.IgnoreCase);
        
        foreach (Match formatMatch in formatMatches)
        {
            var firstArg = formatMatch.Groups[1].Value.Trim();
            var formatString = formatMatch.Groups[2].Value;
            
            // Check if format string is numeric-only (like "0", "#,##0", "0.00", etc.)
            // These are numeric formats and should not be used with date columns
            var isNumericFormat = Regex.IsMatch(formatString, @"^[0#,\\.]+$");
            
            // Check if first argument is likely a date column
            // Look for [Date], [DateColumn], or references that contain "Date"
            var isDateColumn = Regex.IsMatch(firstArg, @"\[.*[Dd]ate.*\]|\[Date\]", RegexOptions.IgnoreCase) ||
                              firstArg.Contains("Date", StringComparison.OrdinalIgnoreCase) ||
                              firstArg.Contains("Time", StringComparison.OrdinalIgnoreCase);
            
            if (isNumericFormat && isDateColumn)
            {
                errors.Add($"Invalid FORMAT usage: FORMAT({firstArg}, \"{formatString}\") - " +
                    $"'{formatString}' is a numeric format string, but the first argument appears to be a date column. " +
                    $"Use a date format string like 'dd/mm/yyyy', 'mm/dd/yyyy', 'yyyy-mm-dd', 'dd-mmm-yyyy', or 'General Date' instead. " +
                    $"If you need to format a date as text, use FORMAT with a proper date format string.");
            }
        }
        
        // Check for common DAX functions and validate their usage
        var functionPattern = @"([A-Z_][A-Z0-9_]*)\s*\(";
        var matches = Regex.Matches(expression, functionPattern, RegexOptions.IgnoreCase);

        foreach (Match match in matches)
        {
            var functionName = match.Groups[1].Value.ToUpperInvariant();
            
            // Validate specific functions
            switch (functionName)
            {
                case "DATE":
                    // DATE validation removed - TOM validation is authoritative
                    // The ExtractFunctionCall method correctly extracts nested calls,
                    // but regex parameter validation is too simplistic for nested functions.
                    // TOM will catch actual DATE parameter errors during ValidateWithTom.
                    // This fixes bug: DATE functions nested in other functions (e.g., CALENDAR(DATE(...), DATE(...)))
                    // were incorrectly rejected by the regex pattern.
                    break;

                case "IF":
                    // IF should have 2 or 3 parameters
                    var ifCall = ExtractFunctionCall(expression, match.Index);
                    if (ifCall != null)
                    {
                        var ifParamsMatch = Regex.Match(ifCall, @"IF\s*\(\s*([^,]+)\s*,\s*([^,)]+)(?:\s*,\s*([^)]+))?\s*\)", RegexOptions.IgnoreCase);
                        if (!ifParamsMatch.Success)
                        {
                            errors.Add("IF function must have 2 or 3 parameters: IF(condition, valueIfTrue, [valueIfFalse])");
                        }
                    }
                    break;

                case "SWITCH":
                    // SWITCH should have at least 2 parameters (expression, value1, result1, ...)
                    // Note: SWITCH can have variable number of parameters, so we just check it's properly formed
                    var switchCall = ExtractFunctionCall(expression, match.Index);
                    if (switchCall != null && switchCall.Length > 7)
                    {
                        // Extract content between parentheses
                        // Find opening paren after "SWITCH"
                        var openParenIndex = switchCall.IndexOf('(');
                        var closeParenIndex = switchCall.LastIndexOf(')');
                        
                        if (openParenIndex >= 0 && closeParenIndex > openParenIndex)
                        {
                            var switchContent = switchCall.Substring(openParenIndex + 1, closeParenIndex - openParenIndex - 1);
                            // Count commas to ensure we have at least 2 parameters (expression + one value/result pair)
                            var commaCount = switchContent.Count(c => c == ',');
                            // SWITCH needs: expression, value1, result1 = at least 2 commas
                            // Or expression, value1, result1, default = at least 2 commas
                            if (commaCount < 2)
                            {
                                errors.Add("SWITCH function must have at least 2 parameters: SWITCH(expression, value1, result1, ...)");
                            }
                        }
                    }
                    break;
            }
        }
    }

    /// <summary>
    /// Extracts a complete function call starting at the given index
    /// </summary>
    private string? ExtractFunctionCall(string expression, int startIndex)
    {
        int parenCount = 0;
        int start = startIndex;
        bool inString = false;
        char stringChar = '\0';

        for (int i = startIndex; i < expression.Length; i++)
        {
            char c = expression[i];

            if ((c == '"' || c == '\'') && (i == 0 || expression[i - 1] != '\\'))
            {
                if (!inString)
                {
                    inString = true;
                    stringChar = c;
                }
                else if (c == stringChar)
                {
                    inString = false;
                    stringChar = '\0';
                }
                continue;
            }

            if (inString)
                continue;

            if (c == '(')
            {
                if (parenCount == 0)
                    start = i;
                parenCount++;
            }
            else if (c == ')')
            {
                parenCount--;
                if (parenCount == 0)
                {
                    return expression.Substring(start, i - start + 1);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Validates a DAX expression using TOM (Tabular Object Model) for authoritative validation
    /// Uses Microsoft's actual DAX parser - the most accurate validation method
    /// </summary>
    /// <param name="expression">The DAX expression to validate</param>
    /// <param name="model">The TOM Model instance (must be connected)</param>
    /// <param name="validationType">Type of validation: Measure, CalculatedColumn, or TableExpression</param>
    /// <returns>Validation result with errors and warnings from TOM</returns>
    public DaxValidationResult ValidateWithTom(string expression, Model model, DaxValidationType validationType = DaxValidationType.Measure)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(expression))
        {
            errors.Add("DAX expression cannot be empty");
            return new DaxValidationResult(false, errors, warnings);
        }

        try
        {
            // First do syntactic validation as a quick check
            var syntacticResult = Validate(expression);
            if (!syntacticResult.IsValid)
            {
                // Return syntactic errors immediately (no need to try TOM)
                return syntacticResult;
            }


            // Use TOM to validate the expression by creating a temporary object
            string tempName = $"__ValidationTemp_{Guid.NewGuid():N}";
            bool validationSucceeded = false;

            try
            {
                switch (validationType)
                {
                    case DaxValidationType.Measure:
                        // Create a temporary measure to validate the expression
                        // Measures belong to tables, so we need a table
                        Table? tempMeasureTable = null;
                        try
                        {
                            tempMeasureTable = model.Tables[tempName];
                        }
                        catch
                        {
                            // Table doesn't exist, create it
                            tempMeasureTable = new Table
                            {
                                Name = tempName,
                                IsHidden = true
                            };
                            model.Tables.Add(tempMeasureTable);
                        }

                        var tempMeasure = new Measure
                        {
                            Name = tempName,
                            Expression = expression
                        };
                        tempMeasureTable.Measures.Add(tempMeasure);
                        break;

                    case DaxValidationType.CalculatedColumn:
                        // Create a temporary calculated column (need a table)
                        // Use the first available table or create a dummy one
                        Table? tempTable = null;
                        try
                        {
                            tempTable = model.Tables[tempName];
                        }
                        catch
                        {
                            // Table doesn't exist, create it
                            tempTable = new Table
                            {
                                Name = tempName,
                                IsHidden = true
                            };
                            model.Tables.Add(tempTable);
                        }

                        var tempColumn = new CalculatedColumn
                        {
                            Name = tempName,
                            Expression = expression
                        };
                        tempTable.Columns.Add(tempColumn);
                        break;

                    case DaxValidationType.TableExpression:
                        // For table expressions, create a calculated table
                        var calculatedTable = new Table
                        {
                            Name = tempName,
                            IsHidden = true
                        };
                        var partition = new Partition
                        {
                            Name = "Partition",
                            Mode = ModeType.Import
                        };
                        var calculatedSource = new CalculatedPartitionSource
                        {
                            Expression = expression
                        };
                        partition.Source = calculatedSource;
                        calculatedTable.Partitions.Add(partition);
                        model.Tables.Add(calculatedTable);
                        break;
                }

                // Attempt to save - TOM will validate the DAX expression
                // This uses Microsoft's actual DAX parser
                model.SaveChanges();

                validationSucceeded = true;
            }
            catch (Exception ex)
            {
                // Extract detailed validation errors from TOM exception using TomErrorExtractor
                // This provides comprehensive error information including XMLA/AMO errors
                var errorDetails = TomErrorExtractor.ExtractError(ex);
                
                // Build comprehensive error message from TOM error details
                var errorMessage = errorDetails.ComprehensiveMessage;
                
                // If comprehensive message is empty, fall back to primary message
                if (string.IsNullOrWhiteSpace(errorMessage))
                {
                    errorMessage = errorDetails.PrimaryMessage;
                    
                    // Add inner messages if available
                    if (errorDetails.InnerMessages.Any())
                    {
                        errorMessage += "\n" + string.Join("\n", errorDetails.InnerMessages.Select(m => $"  - {m}"));
                    }
                }
                
                // For OperationException (common TOM exception type), it's definitely a DAX validation error
                if (ex is Microsoft.AnalysisServices.OperationException)
                {
                    errors.Add($"DAX validation error (from Microsoft TOM parser):\n{errorMessage}");
                }
                else
                {
                    // Check if it's a DAX-related error based on content
                    var isDaxError = errorMessage.Contains("syntax error", StringComparison.OrdinalIgnoreCase) ||
                                    errorMessage.Contains("invalid", StringComparison.OrdinalIgnoreCase) ||
                                    errorMessage.Contains("cannot be resolved", StringComparison.OrdinalIgnoreCase) ||
                                    errorMessage.Contains("DAX", StringComparison.OrdinalIgnoreCase) ||
                                    errorMessage.Contains("expression", StringComparison.OrdinalIgnoreCase) ||
                                    errorDetails.ErrorCode == PbiErrorCode.InvalidExpression;
                    
                    if (isDaxError)
                    {
                        errors.Add($"DAX validation error (from Microsoft TOM parser):\n{errorMessage}");
                    }
                    else
                    {
                        // Might be a connection or other issue, but still report it
                        errors.Add($"DAX validation failed:\n{errorMessage}");
                    }
                }
            }
            finally
            {
                // Clean up temporary objects
                try
                {
                    switch (validationType)
                    {
                        case DaxValidationType.Measure:
                            // Remove the measure and potentially the table
                            var measureTable = model.Tables[tempName];
                            if (measureTable.Measures.Contains(tempName))
                            {
                                measureTable.Measures.Remove(tempName);
                            }
                            // Only remove table if we created it and it's empty
                            if (measureTable.Measures.Count == 0 && measureTable.Columns.Count == 0 && measureTable.Partitions.Count == 0)
                            {
                                model.Tables.Remove(tempName);
                            }
                            break;

                        case DaxValidationType.CalculatedColumn:
                            // Remove the column and potentially the table
                            var table = model.Tables[tempName];
                            if (table.Columns.Contains(tempName))
                            {
                                table.Columns.Remove(tempName);
                            }
                            // Only remove table if we created it and it's empty
                            if (table.Columns.Count == 0 && table.Partitions.Count == 0)
                            {
                                model.Tables.Remove(tempName);
                            }
                            break;

                        case DaxValidationType.TableExpression:
                            if (model.Tables.Contains(tempName))
                            {
                                model.Tables.Remove(tempName);
                            }
                            break;
                    }

                    // Only save if validation succeeded (to clean up) or if we need to remove temp objects
                    if (validationSucceeded || errors.Count > 0)
                    {
                        try
                        {
                            model.SaveChanges();
                        }
                        catch
                        {
                            // Ignore cleanup errors
                        }
                    }
                }
                catch
                {
                    // Ignore cleanup errors - temp objects will be cleaned up on next model refresh
                }
            }

            if (validationSucceeded)
            {
                warnings.Add("DAX expression validated successfully using Microsoft's TOM parser");
            }
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("not connected") || ex.Message.Contains("Connection"))
        {
            // Model is not connected - fall back to syntactic validation
            warnings.Add("Model not connected - using syntactic validation only. For full validation, ensure Power BI Desktop is connected.");
            return Validate(expression);
        }
        catch (Exception ex)
        {
            // Unexpected error - fall back to syntactic validation
            warnings.Add($"TOM validation unavailable: {ex.Message}. Using syntactic validation only.");
            return Validate(expression);
        }

        return new DaxValidationResult(errors.Count == 0, errors, warnings);
    }
}

/// <summary>
/// Type of DAX validation to perform
/// </summary>
public enum DaxValidationType
{
    /// <summary>
    /// Validate as a measure expression
    /// </summary>
    Measure,
    
    /// <summary>
    /// Validate as a calculated column expression
    /// </summary>
    CalculatedColumn,
    
    /// <summary>
    /// Validate as a table expression (EVALUATE, DATATABLE, etc.)
    /// </summary>
    TableExpression
}

/// <summary>
/// Result of DAX expression validation
/// </summary>
public class DaxValidationResult
{
    public bool IsValid { get; }
    public List<string> Errors { get; }
    public List<string> Warnings { get; }
    public int ErrorCount => Errors.Count;
    public int WarningCount => Warnings.Count;

    public DaxValidationResult(bool isValid, List<string> errors, List<string> warnings)
    {
        IsValid = isValid;
        Errors = errors;
        Warnings = warnings;
    }
}

