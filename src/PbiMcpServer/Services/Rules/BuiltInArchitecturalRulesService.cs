using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Services.Rules;

/// <summary>
/// Built-in architectural rules - ALWAYS enforced regardless of workspace rules
/// These are hard boundaries for TOM API safety
/// </summary>
public class BuiltInArchitecturalRulesService
{
    private readonly ModelHealthStateService? _modelHealth;
    private readonly ITableRiskClassifier _riskClassifier;
    private readonly FileLogger? _logger;

    public BuiltInArchitecturalRulesService(
        ModelHealthStateService? modelHealth = null,
        ITableRiskClassifier? riskClassifier = null,
        FileLogger? logger = null)
    {
        _modelHealth = modelHealth;
        _riskClassifier = riskClassifier ?? new TableRiskClassifier();
        _logger = logger;
    }

    /// <summary>
    /// Validates operation against built-in architectural rules
    /// Returns critical errors that BLOCK operations
    /// </summary>
    public ArchitecturalValidationResult ValidateArchitecturalBoundaries(OperationContext context)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        // RULE ZERO: Prevent Operations on Corrupted Model State (Safety Rule)
        // Model health state machine - checks FROZEN/POISONED states before any other validation
        // Rule Type: Safety (prevents model corruption - hard stop, no overrides)
        // Check context first (for testing), then fall back to health service
        var healthState = context.ModelHealthState != ModelHealthState.Clean 
            ? context.ModelHealthState 
            : (_modelHealth?.CurrentState ?? ModelHealthState.Clean);
        context.ModelHealthState = healthState;
        
        if (healthState == ModelHealthState.Frozen)
        {
            // FROZEN state: Block writes, allow safe reads
            if (IsWriteOperation(context.OperationType))
            {
                errors.Add($"ARCHITECTURAL BOUNDARY ENFORCED: Model is FROZEN. " +
                          $"Reason: {_modelHealth?.FrozenReason ?? "Unknown"}. " +
                          $"Action Required: Close Power BI Desktop and restart. " +
                          $"Read-only operations are allowed.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
            // Read operations are allowed in FROZEN state
        }
        else if (healthState == ModelHealthState.Poisoned)
        {
            // POISONED state: Block writes, allow reads
            if (IsWriteOperation(context.OperationType))
            {
                errors.Add($"ARCHITECTURAL BOUNDARY ENFORCED: Model is POISONED. " +
                          $"Reason: {_modelHealth?.PoisonedReason ?? "Unknown"}. " +
                          $"Action Required: Close Power BI Desktop and restart. " +
                          $"Read-only operations are allowed.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
        }

        // RULE ONE: Prevent Type Inference During Calc Table Materialization (Safety Rule)
        // DATATABLE via TOM API is UNCONDITIONALLY BLOCKED (hardcoded safety net)
        // Other table-returning DAX patterns (DISTINCT, ADDCOLUMNS, etc.) are enforced via
        // CORE_005 and DIM_006 rules in abis-compliance-rules.json with severity="Critical"
        // Rule Type: Safety (prevents model corruption - hard stop, no exceptions)
        if (context.OperationType == OperationType.CreateTable &&
            context.Expression != null)
        {
            var cleanedExpression = RemoveComments(context.Expression);
            
            // DATATABLE is the ONLY hardcoded block - it triggers type inference which is fundamentally unsafe
            // All other patterns (DISTINCT, SELECTCOLUMNS, etc.) are enforced via JSON rules (CORE_005, DIM_006)
            if (Regex.IsMatch(
                cleanedExpression, 
                @"\bDATATABLE\s*\(", 
                RegexOptions.IgnoreCase))
            {
                errors.Add("ARCHITECTURAL BOUNDARY: DATATABLE via TOM API is UNCONDITIONALLY BLOCKED. " +
                          "Reason: DATATABLE triggers type inference during calc table materialization " +
                          "(TMTransaction::InferTypesForCalcPartition), which is fundamentally unsafe " +
                          "in Desktop's non-transactional TOM implementation. " +
                          "Type inference failures corrupt the model's in-memory type system, leading to POISONED/FROZEN state. " +
                          "RECOMMENDED: Use Desktop UI or Power Query M for table creation. " +
                          "NOTE: Other table-returning DAX patterns (DISTINCT, SELECTCOLUMNS, etc.) are blocked " +
                          "by CORE_005 and DIM_006 rules in abis-compliance-rules.json.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
        }

        // RULE TWO: Prevent Missing Mashup Query Mappings (Safety Rule)
        // Creating NEW M partition tables via TOM API is UNCONDITIONALLY BLOCKED
        // Reason: TOM API does not automatically register Mashup query mappings for programmatically-created M partitions.
        // When reports load, QueryStalenessEvaluator expects mappings in queryOriginalNameToRuntimeIdMap.
        // Missing mappings cause QueryStalenessEvaluator crashes.
        // Rule Type: Safety (prevents QueryStalenessEvaluator crashes - hard stop, no overrides)
        // NOTE: Mapping verification must be computed server-side in capability, not trusted from callers
        if (context.OperationType == OperationType.CreatePowerQueryTable)
        {
            // This validation happens BEFORE capability execution
            // The capability will compute IsUpdatingExistingMashupQuery and HasVerifiedMashupMapping server-side
            // For now, we block all M partition creation - capability will check and allow updates if verified
            errors.Add("ARCHITECTURAL BOUNDARY ENFORCED: Creating NEW M partition tables via TOM API is UNCONDITIONALLY BLOCKED. " +
                      "This is not conditional on model health - it is a hard architectural rule. " +
                      "Reason: TOM API does not automatically register Mashup query mappings for programmatically-created M partitions. " +
                      "When reports load, QueryStalenessEvaluator expects mappings in queryOriginalNameToRuntimeIdMap. " +
                      "Missing mappings cause: System.InvalidOperationException: Sequence contains no elements. " +
                      "This is a fundamental limitation of Desktop's TOM API - not fixable via workarounds. " +
                      "ALLOWED ALTERNATIVE: Create NEW M partitions ONLY via Power BI Desktop UI " +
                      "(Enter Data or Transform Data buttons), which automatically registers Mashup queries correctly. " +
                      "CONSTRAINED ALLOW: Updating EXISTING mashup-backed partitions is allowed IF mapping is verified server-side. " +
                      "NO_OVERRIDE: Zero tolerance for NEW creation. This is an architectural boundary, not a best-practice guideline.");
            return new ArchitecturalValidationResult(false, errors, warnings);
        }

        // RULE THREE: Govern Type Inference Exposure Based on Expression Risk (Safety Rule)
        // Uses ITableRiskClassifier to classify expressions, then applies policy to govern inference exposure
        // Prevents high-risk expressions that trigger unsafe type inference paths
        // Note: This does NOT claim zero inference ever happens - Medium risk expressions may trigger inference
        // but are allowed when CLEAN + user opt-in
        // Rule Type: Safety (prevents unsafe type inference - hard stop for high risk, conditional for medium)
        if (context.OperationType == OperationType.CreateTable &&
            context.Expression != null)
        {
            var riskLevel = _riskClassifier.ClassifyExpression(context.Expression, context.ModelMetadata);
            
            if (riskLevel == TableExpressionRisk.High)
            {
                // High risk: Always blocked (DATATABLE, constant rows with explicit types)
                errors.Add("HIGH RISK: Table expression uses high-risk pattern that triggers TOM type inference. " +
                          "High-risk patterns: DATATABLE, constant rows with explicit types, heavy type inference paths. " +
                          "These are blocked unconditionally. Use safe alternatives: Desktop UI or low-risk DAX functions.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
            else if (riskLevel == TableExpressionRisk.Medium)
            {
                // Medium risk: Only allowed when CLEAN + user opt-in
                if (healthState != ModelHealthState.Clean)
                {
                    errors.Add("MEDIUM RISK: Table expression uses medium-risk pattern. " +
                              "Medium-risk patterns: calculated tables referencing volatile dependencies, ambiguous types, " +
                              "or evaluation-triggering functions (SELECTCOLUMNS, SUMMARIZECOLUMNS, FILTER). " +
                              "Only allowed when model is CLEAN and user explicitly opts in. " +
                              "Current model state: " + healthState + ". " +
                              "Use low-risk alternatives or wait for CLEAN state.");
                    return new ArchitecturalValidationResult(false, errors, warnings);
                }
                else if (!context.UserOptInForMediumRisk)
                {
                    errors.Add("MEDIUM RISK: Table expression uses medium-risk pattern. " +
                              "Requires explicit user opt-in even when model is CLEAN. " +
                              "Set 'userOptInForMediumRisk: true' to proceed.");
                    return new ArchitecturalValidationResult(false, errors, warnings);
                }
                else
                {
                    warnings.Add("MEDIUM RISK: Table expression uses medium-risk pattern. " +
                               "Proceeding with user opt-in. Consider using low-risk alternatives for better reliability.");
                }
            }
            // Low risk: Always allowed when CLEAN (CALENDAR, GENERATESERIES - contract-based, no model dependency)
        }

        // RULE FOUR: Prevent DAX Syntax Errors from Concatenated VAR/RETURN (Semantic Rule)
        // Ensures newlines separate VAR and RETURN keywords to prevent syntax errors
        // Rule Type: Semantic (prevents DAX syntax errors - blocks operation)
        if (context.Expression != null)
        {
            if (Regex.IsMatch(context.Expression, @"[\)\]]VAR\s", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(context.Expression, @"[\)\]]RETURN\s", RegexOptions.IgnoreCase))
            {
                errors.Add("CRITICAL SYNTAX ERROR: DAX VAR/RETURN statements concatenated without line breaks. " +
                          "Error: 'Falsche Syntax für [variable]'. " +
                          "Solution: Ensure newlines (\\n) separate each VAR and RETURN keyword.");
            }
        }

        // RULE FIVE: Prevent Scalar Expressions in Table Context (Semantic Rule)
        // Ensures calculated table expressions return TABLE, not SCALAR
        // Rule Type: Semantic (prevents DAX type misuse - blocks operation)
        if ((context.OperationType == OperationType.CreateTable || context.OperationType == OperationType.UpdateTable) &&
            context.Expression != null)
        {
            var scalarPatterns = new[] { "SUM(", "AVERAGE(", "COUNT(", "MIN(", "MAX(", "CALCULATE(" };
            var upperExpr = context.Expression.ToUpperInvariant();
            if (scalarPatterns.Any(p => upperExpr.StartsWith(p)))
            {
                errors.Add("CRITICAL ERROR: Calculated table expression returns SCALAR, not TABLE. " +
                          "Solutions: (1) Wrap in ROW(), (2) Use GENERATESERIES + ADDCOLUMNS, " +
                          "(3) Use SUMMARIZECOLUMNS, (4) Use DATATABLE for static lookups.");
            }
        }

        // RULE SIX: Prevent Table Expressions in Measure Context (Semantic Rule)
        // Ensures measure expressions return SCALAR, not TABLE
        // Rule Type: Semantic (prevents DAX type misuse - blocks operation)
        if ((context.OperationType == OperationType.CreateMeasure || context.OperationType == OperationType.UpdateMeasure) &&
            context.Expression != null)
        {
            var tablePatterns = new[] { "FILTER(", "ALL(", "VALUES(", "CALENDAR(", "CALCULATETABLE(" };
            var upperExpr = context.Expression.ToUpperInvariant();
            if (tablePatterns.Any(p => upperExpr.StartsWith(p)))
            {
                errors.Add("CRITICAL ERROR: Measure expression returns TABLE, not SCALAR. " +
                          "Solutions: (1) Wrap in COUNTROWS(), (2) Use SUMX/MAXX/MINX, " +
                          "(3) Use CALCULATE with table as filter.");
            }
        }

        // RULE SEVEN: DATATABLE with CURRENCY Type - Now handled by RULE ONE
        // CURRENCY check moved to RULE ONE to consolidate all DATATABLE validation in one place

        // RULE D: Prevent Invalid Column Names (Structural Rule)
        // Validates column name: length, characters, reserved keywords, uniqueness
        // Prevents TOM API errors from invalid column names
        // Rule Type: Structural (prevents invalid TOM objects - blocks operation with fix guidance)
        if ((context.OperationType == OperationType.CreateColumn || context.OperationType == OperationType.UpdateColumn) &&
            !string.IsNullOrWhiteSpace(context.ColumnName))
        {
            var columnName = context.ColumnName.Trim();
            
            // Length validation: max 128 characters (TOM limit)
            if (columnName.Length > 128)
            {
                errors.Add($"CRITICAL: Column name exceeds maximum length of 128 characters. " +
                          $"Current length: {columnName.Length}. " +
                          $"Please shorten the column name.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
            
            // Empty name check
            if (columnName.Length == 0)
            {
                errors.Add("CRITICAL: Column name cannot be empty.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
            
            // Reserved keywords check (common DAX reserved words)
            var reservedKeywords = new[] { "AND", "OR", "NOT", "IF", "THEN", "ELSE", "TRUE", "FALSE", "BLANK", 
                                           "CALCULATE", "FILTER", "ALL", "VALUES", "DISTINCT", "RELATED", 
                                           "SUM", "AVERAGE", "COUNT", "MIN", "MAX", "VAR", "RETURN" };
            var upperColumnName = columnName.ToUpperInvariant();
            if (reservedKeywords.Contains(upperColumnName))
            {
                errors.Add($"CRITICAL: Column name '{columnName}' is a reserved DAX keyword. " +
                          $"Please use a different name. Reserved keywords: {string.Join(", ", reservedKeywords)}");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
            
            // Character validation: Allow letters, numbers, underscore, space (but not leading/trailing spaces)
            // TOM allows: letters, digits, underscore, space (but column names with spaces should be quoted in DAX)
            if (!Regex.IsMatch(columnName, @"^[a-zA-Z_][a-zA-Z0-9_\s]*[a-zA-Z0-9_]$|^[a-zA-Z_]$", RegexOptions.None))
            {
                errors.Add($"CRITICAL: Column name '{columnName}' contains invalid characters. " +
                          $"Column names must start with a letter or underscore, contain only letters, digits, underscores, and spaces, " +
                          $"and end with a letter, digit, or underscore. " +
                          $"Spaces are allowed but the column must be quoted in DAX expressions.");
            }
            
            // Uniqueness check (if table and metadata available)
            if (context.OperationType == OperationType.CreateColumn &&
                !string.IsNullOrWhiteSpace(context.TableName) &&
                context.ModelMetadata?.TableColumns != null &&
                context.ModelMetadata.TableColumns.TryGetValue(context.TableName, out var existingColumns))
            {
                if (existingColumns.Contains(columnName, StringComparer.OrdinalIgnoreCase))
                {
                    errors.Add($"CRITICAL: Column name '{columnName}' already exists in table '{context.TableName}'. " +
                              $"Column names must be unique within a table.");
                    return new ArchitecturalValidationResult(false, errors, warnings);
                }
            }
        }

        // RULE E: Prevent Unsupported Data Types (Structural Rule)
        // Validates that data type is from supported list
        // Prevents TOM API errors from unsupported data types
        // Rule Type: Structural (prevents invalid TOM objects - blocks operation with fix guidance)
        if ((context.OperationType == OperationType.CreateColumn || context.OperationType == OperationType.UpdateColumn) &&
            !string.IsNullOrWhiteSpace(context.DataType))
        {
            var dataType = context.DataType.Trim().ToUpperInvariant();
            var supportedTypes = new[] { 
                "INTEGER", "INT64", "DOUBLE", "DECIMAL", "STRING", "TEXT", 
                "BOOLEAN", "BOOL", "DATETIME", "DATE", "CURRENCY" 
            };
            
            if (!supportedTypes.Contains(dataType) && 
                !Enum.TryParse<Microsoft.AnalysisServices.Tabular.DataType>(dataType, true, out _))
            {
                errors.Add($"CRITICAL: Data type '{context.DataType}' is not supported. " +
                          $"Supported types: {string.Join(", ", supportedTypes)}. " +
                          $"Or use TOM enum values: Int64, Double, String, DateTime, Date, Boolean, Decimal, Currency.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
        }

        // RULE A: Column Type Detection (Data vs Calculated)
        // Determines if column is data column (from Power Query) or calculated column (has DAX expression)
        // This is informational - actual column type is determined by presence of expression
        // Rule A is implicit: if expression provided → calculated column, else → data column
        // This rule validates the logic but doesn't block - it's used by other rules (B, EIGHT)

        // RULE B: Prevent Adding Data Columns to Calculated Tables (Structural Rule)
        // Blocks adding DATA columns to calculated tables (tables with CalculatedPartitionSource)
        // Calculated tables can only have calculated columns (with expressions) or CalculatedTableColumn objects
        // Reason: Calculated tables are immutable - cannot add data columns after creation
        // Rule Type: Structural (prevents invalid TOM objects - blocks operation with fix guidance)
        if (context.OperationType == OperationType.CreateColumn &&
            !string.IsNullOrWhiteSpace(context.TableName) &&
            string.IsNullOrWhiteSpace(context.Expression) && // No expression = data column attempt
            context.ModelMetadata?.TableIsCalculated != null)
        {
            if (context.ModelMetadata.TableIsCalculated.TryGetValue(context.TableName, out var isCalculated) && isCalculated)
            {
                errors.Add($"ARCHITECTURAL BOUNDARY: Cannot add DATA column to calculated table '{context.TableName}'. " +
                          $"Calculated tables (tables with DAX expressions) are immutable - you cannot add data columns. " +
                          $"Solution: (1) Add a CALCULATED column with a DAX expression instead, " +
                          $"(2) Use CalculatedTableColumn if you need to reference a column from the table's DAX expression, " +
                          $"(3) Convert the table to a regular Power Query table if you need to add data columns.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
        }

        // RULE EIGHT: Prevent Type Inference During Calculated Table Column Materialization (Safety Rule)
        // Blocks CURRENCY type in calculated table columns to prevent type inference failures
        // Reason: CURRENCY type in calculated table columns triggers TMTransaction::InferTypesForCalcPartition
        // which fails with locale 4096 error, leading to model corruption (FROZEN/POISONED state)
        // Rule Type: Safety (prevents model corruption - hard stop, no overrides)
        if (context.OperationType == OperationType.CreateColumn &&
            !string.IsNullOrWhiteSpace(context.TableName) &&
            !string.IsNullOrWhiteSpace(context.Expression) && // Has expression = calculated column
            context.ModelMetadata?.TableIsCalculated != null)
        {
            // Check if target table is a calculated table
            bool isCalculatedTable = context.ModelMetadata.TableIsCalculated.TryGetValue(context.TableName, out var calcTable) && calcTable;
            
            // Check if data type is CURRENCY
            bool isCurrencyType = !string.IsNullOrWhiteSpace(context.DataType) &&
                                  context.DataType.Trim().ToUpperInvariant() == "CURRENCY";
            
            // Also check expression for CURRENCY type references
            bool expressionHasCurrency = !string.IsNullOrWhiteSpace(context.Expression) &&
                                        context.Expression.ToUpperInvariant().Contains("CURRENCY");
            
            if (isCalculatedTable && (isCurrencyType || expressionHasCurrency))
            {
                errors.Add("CRITICAL: CURRENCY type in calculated table columns is BLOCKED unconditionally. " +
                          $"Target table '{context.TableName}' is a calculated table (has DAX expression). " +
                          "CURRENCY type in calculated table columns triggers TMTransaction::InferTypesForCalcPartition " +
                          "which fails with locale 4096 error, leading to model corruption (FROZEN/POISONED state). " +
                          "Solution: Use DOUBLE type instead and format as currency using FORMAT() function in DAX " +
                          "or column formatting in Power BI Desktop. " +
                          "Example: Change CURRENCY type to DOUBLE, then use FORMAT([Amount], \"Currency\") in expressions.");
                return new ArchitecturalValidationResult(false, errors, warnings);
            }
            else if (isCalculatedTable && !isCurrencyType && !expressionHasCurrency)
            {
                // Safe - calculated table column without CURRENCY type
                warnings.Add($"Creating calculated column in calculated table '{context.TableName}'. " +
                           "Ensure expression does not use CURRENCY type to avoid locale 4096 errors.");
            }
        }

        // RULE NINE: Model State Stability - Operation Sequencing
        // Note: This is a policy rule - actual sequencing is enforced by ModelOperationScheduler
        // This rule provides warnings about rapid operations
        // Time tracking would need to be added to OperationContext or tracked at service level
        // For now, this is documented as a policy rule
        if (IsWriteOperation(context.OperationType))
        {
            warnings.Add("MODEL STABILITY: Ensure 2+ seconds delay between successive write operations " +
                        "(CREATE/UPDATE/DELETE) to allow QueryStalenessEvaluator to stabilize. " +
                        "Insufficient delays can cause query mapping corruption and QueryStalenessEvaluator crashes. " +
                        "Current implementation uses 600ms delays - consider increasing to 2000ms minimum. " +
                        "Note: Actual sequencing is enforced by ModelOperationScheduler and WriteLeaseService.");
        }

        return new ArchitecturalValidationResult(errors.Count == 0, errors, warnings);
    }

    private bool IsWriteOperation(OperationType operationType)
    {
        return operationType == OperationType.CreateTable ||
               operationType == OperationType.CreateMeasure ||
               operationType == OperationType.CreatePowerQueryTable ||
               operationType == OperationType.UpdateTable ||
               operationType == OperationType.UpdateMeasure ||
               operationType == OperationType.DeleteTable ||
               operationType == OperationType.DeleteMeasure ||
               operationType == OperationType.CreateColumn ||
               operationType == OperationType.UpdateColumn ||
               operationType == OperationType.DeleteColumn ||
               operationType == OperationType.CreateRelationship ||
               operationType == OperationType.UpdateRelationship ||
               operationType == OperationType.DeleteRelationship;
    }

    private string RemoveComments(string expression)
    {
        // Remove single-line comments (// ...)
        var lines = expression.Split('\n');
        var cleanedLines = new List<string>();
        
        foreach (var line in lines)
        {
            var commentIndex = line.IndexOf("//", StringComparison.Ordinal);
            if (commentIndex >= 0)
            {
                cleanedLines.Add(line.Substring(0, commentIndex));
            }
            else
            {
                cleanedLines.Add(line);
            }
        }
        
        return string.Join("\n", cleanedLines);
    }

}

