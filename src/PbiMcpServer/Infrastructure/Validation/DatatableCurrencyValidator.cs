using System;
using System.Text.RegularExpressions;

namespace PbiMcpServer.Infrastructure.Validation;

/// <summary>
/// Validates DATATABLE expressions to prevent locale 4096 errors and QueryStalenessEvaluator crashes.
/// Blocks DATATABLE expressions that use CURRENCY type, which causes Power BI Desktop crashes.
/// </summary>
public class DatatableCurrencyValidator
{
    private static readonly Regex CurrencyInDatatable = new Regex(
        @"DATATABLE\s*\([^)]*CURRENCY",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.Multiline
    );

    /// <summary>
    /// Validates a DAX expression for DATATABLE with CURRENCY type usage.
    /// </summary>
    /// <param name="expression">The DAX expression to validate</param>
    /// <returns>Validation result indicating if the expression is valid and any errors/suggestions</returns>
    public DatatableCurrencyValidationResult Validate(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression))
        {
            return DatatableCurrencyValidationResult.Success();
        }

        // Check if expression contains DATATABLE
        if (!expression.Contains("DATATABLE", StringComparison.OrdinalIgnoreCase))
        {
            return DatatableCurrencyValidationResult.Success();
        }

        // Check for CURRENCY type in DATATABLE
        if (CurrencyInDatatable.IsMatch(expression))
        {
            // Check if it's a small data set (<= 20 rows)
            var rowCount = CountRowsInDatatable(expression);
            const int SmallDataSetThreshold = 20;
            
            if (rowCount > SmallDataSetThreshold)
            {
                // Large data set with CURRENCY - block it
                var suggestion = expression.Replace("CURRENCY", "DOUBLE", StringComparison.OrdinalIgnoreCase);
                
                return new DatatableCurrencyValidationResult
                {
                    IsValid = false,
                    ErrorCode = "DATATABLE_CURRENCY_BLOCKED_LARGE",
                    Message = "DATATABLE with CURRENCY type is blocked for large data sets (> 20 rows). " +
                             "This combination causes locale 4096 errors and Power BI Desktop crashes. " +
                             "Solution: Replace CURRENCY with DOUBLE in your expression. " +
                             "You can format the column as currency in Power BI Desktop after creation. " +
                             "For large data sets, consider using CALENDAR/ADDCOLUMNS/GENERATESERIES instead.",
                    Suggestion = suggestion,
                    OriginalExpression = expression
                };
            }
            else
            {
                // Small data set with CURRENCY - allow but warn
                var suggestion = expression.Replace("CURRENCY", "DOUBLE", StringComparison.OrdinalIgnoreCase);
                
                return new DatatableCurrencyValidationResult
                {
                    IsValid = true, // Allow small sets
                    ErrorCode = "DATATABLE_CURRENCY_WARNING",
                    Message = "WARNING: DATATABLE with CURRENCY type in small data set may cause locale 4096 errors. " +
                             "Consider using DOUBLE type instead and format as currency using FORMAT() function or column formatting. " +
                             "Example: Change CURRENCY to DOUBLE in your DATATABLE expression.",
                    Suggestion = suggestion,
                    OriginalExpression = expression
                };
            }
        }

        return DatatableCurrencyValidationResult.Success();
    }

    /// <summary>
    /// Counts the number of rows in a DATATABLE expression
    /// </summary>
    private int CountRowsInDatatable(string expression)
    {
        // Find the row data section (starts with {{...}})
        // Pattern: {{row1}, {row2}, ...}
        // Count occurrences of complete row blocks
        
        var rowDataPattern = @"\{\s*\{[^}]+\}\s*(?:,\s*\{[^}]+\}\s*)*\}";
        var rowDataMatch = Regex.Match(expression, rowDataPattern, RegexOptions.IgnoreCase);
        if (rowDataMatch.Success)
        {
            var rowData = rowDataMatch.Value;
            // Count individual row blocks: {value...}
            var individualRowPattern = @"\{\s*[^}]+\}\s*";
            var rowMatches = Regex.Matches(rowData, individualRowPattern);
            return rowMatches.Count;
        }
        
        // If we can't parse, assume it's large (be conservative)
        return 100;
    }
}

/// <summary>
/// Result of DATATABLE CURRENCY validation
/// </summary>
public class DatatableCurrencyValidationResult
{
    public bool IsValid { get; set; }
    public string? ErrorCode { get; set; }
    public string? Message { get; set; }
    public string? Suggestion { get; set; }
    public string? OriginalExpression { get; set; }

    public static DatatableCurrencyValidationResult Success()
    {
        return new DatatableCurrencyValidationResult { IsValid = true };
    }
}

