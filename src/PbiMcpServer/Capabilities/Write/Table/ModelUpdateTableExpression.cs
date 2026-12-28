using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Validation;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Table;

/// <summary>
/// table_update_expression tool - Updates the DAX expression of a calculated table
/// </summary>
public class ModelUpdateTableExpression : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly DaxExpressionValidator _daxValidator;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: ModelingEngine and SafetyLayer removed - replaced with direct TOM operations + robustness kernel
    // Note: DaxAutoFixService removed in Phase 5 - replaced with direct SaveChangesAsync (robustness kernel handles retries)
    // Note: TableExpressionGenerator removed - only pure DAX expressions are supported now
    public ModelUpdateTableExpression(
        IModelOperations modelOperations,
        DaxExpressionValidator daxValidator,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _daxValidator = daxValidator;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.tableUpdateExpression";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        string? tableName = null;
        string? expression = null;
        
        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("table", out var tableElement))
            {
                throw new ArgumentException("Table name is required");
            }

            tableName = tableElement.GetString();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new ArgumentException("Table name cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("expression", out var exprElement))
            {
                throw new ArgumentException("Expression is required");
            }

            expression = exprElement.GetString();
            if (string.IsNullOrWhiteSpace(expression))
            {
                throw new ArgumentException("Expression cannot be empty");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Updating table expression for table '{tableName}'", cancellationToken);

            // ABIS Rules Integration: Validate operation against architectural boundaries
            if (_unifiedRuleValidation != null)
            {
                _modelOperations.RefreshModel();
                _modelOperations.EnsureConnected();
                var modelForValidation = _modelOperations.GetModel();
                
                var modelMetadata = new ModelMetadata
                {
                    HasExistingTables = modelForValidation.Tables.Count > 0,
                    HasExistingColumns = modelForValidation.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                        .Any(t => t.Columns.Count > 0)
                };
                
                var operationContext = new OperationContext
                {
                    OperationType = OperationType.UpdateTable,
                    Expression = expression,
                    TableName = tableName,
                    ModelMetadata = modelMetadata,
                    UserOptInForMediumRisk = parameters.Value.TryGetProperty("userOptInForMediumRisk", out var optInElement) 
                        && (optInElement.ValueKind == JsonValueKind.True || 
                            (optInElement.ValueKind == JsonValueKind.String && 
                             optInElement.GetString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true))
                };
                
                var validationResult = await _unifiedRuleValidation.ValidateAsync(
                    operationContext,
                    workspaceRules: parameters,
                    cancellationToken);
                
                if (!validationResult.CanProceed || validationResult.IsBlocked)
                {
                    var errorMessage = validationResult.CriticalErrors.Count > 0
                        ? string.Join("\n", validationResult.CriticalErrors)
                        : "Operation blocked by architectural rules";
                    
                    if (_logger != null)
                    {
                        await _logger.LogErrorAsync(
                            $"Table expression update blocked by architectural rules: {errorMessage}",
                            cancellationToken: cancellationToken);
                    }
                    
                    throw new InvalidOperationException(errorMessage);
                }
                
                // Log warnings if any
                if (validationResult.Warnings.Count > 0 && _logger != null)
                {
                    await _logger.LogWarningAsync(
                        $"Architectural rule validation warnings:\n{string.Join("\n", validationResult.Warnings)}",
                        cancellationToken);
                }
                
                // Use fixed expression if provided
                if (!string.IsNullOrWhiteSpace(validationResult.FixedExpression))
                {
                    expression = validationResult.FixedExpression;
                }
            }

            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();

            if (!model.Tables.Contains(tableName))
            {
                throw new InvalidOperationException($"Table '{tableName}' not found");
            }

            var table = model.Tables[tableName];

            // Find calculated partition source
            CalculatedPartitionSource? calculatedSource = null;
            Microsoft.AnalysisServices.Tabular.Partition? targetPartition = null;
            string? partitionName = null;

            foreach (var partition in table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
            {
                if (partition.Source is CalculatedPartitionSource cSource)
                {
                    calculatedSource = cSource;
                    targetPartition = partition;
                    partitionName = partition.Name;
                    break;
                }
            }

            if (calculatedSource == null)
            {
                // Check if table has any partitions at all
                if (!table.Partitions.Any())
                {
                    throw new InvalidOperationException(
                        $"Table '{tableName}' has no partitions. Cannot update expression for a non-calculated table.");
                }

                // Check partition source types
                var sourceTypes = table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>()
                    .Select(p => p.Source?.GetType().Name ?? "null")
                    .Distinct()
                    .ToList();

                // A Power Query table is the common case here, and it has a supported update path -
                // just a different one. This tool only speaks DAX, so name the right tool rather than
                // leaving the caller at a dead end.
                if (table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>()
                        .Any(p => p.Source is MPartitionSource))
                {
                    throw new InvalidOperationException(
                        $"Table '{tableName}' is a Power Query (M) table, not a calculated (DAX) table, so its " +
                        "expression cannot be updated here - table_update_expression only accepts DAX. " +
                        "Use pbi_write_table (action: \"upsert\", name: \"" + tableName + "\", mExpression: <M code>) " +
                        "to change the M expression, or partition_get_expression to read the current one.");
                }

                throw new InvalidOperationException(
                    $"Table '{tableName}' is not a calculated table. " +
                    $"Partition source types: {string.Join(", ", sourceTypes)}. " +
                    $"Only tables with CalculatedPartitionSource can have their DAX expressions updated.");
            }

            var oldExpression = calculatedSource.Expression ?? string.Empty;

            // Check the new expression syntactically (warnings only, does not block the write).
            // This used to call ValidateWithTom, which adds a temporary calculated table to the live
            // model and saves it, twice, to see whether the engine accepts the expression. If its
            // cleanup failed, a hidden __ValidationTemp_ table stayed in the user's model. The save
            // below reports the same engine error without that side effect.
            var daxValidationResult = _daxValidator.Validate(expression);

            // Convert validation errors to warnings (optional validation - does not block operations)
            if (!daxValidationResult.IsValid && daxValidationResult.Errors.Count > 0)
            {
                var validationIssues = string.Join("\n", daxValidationResult.Errors);
                if (_logger != null)
                {
                    await _logger.LogWarningAsync(
                        $"DAX expression validation found potential issues (operation will proceed):\n{validationIssues}",
                        cancellationToken);
                }
                // Add errors as warnings so they're included in the warning list
                daxValidationResult.Warnings.AddRange(daxValidationResult.Errors);
            }

            if (daxValidationResult.Warnings.Count > 0 && _logger != null)
            {
                await _logger.LogWarningAsync($"DAX expression validation warnings:\n{string.Join("\n", daxValidationResult.Warnings)}", cancellationToken);
            }

            // Refresh model before save to ensure fresh connection
            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
            model = _modelOperations.GetModel();
            table = model.Tables[tableName];
            
            // Re-get the calculated source after refresh
            calculatedSource = null;
            foreach (var partition in table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
            {
                if (partition.Source is CalculatedPartitionSource cSource)
                {
                    calculatedSource = cSource;
                    targetPartition = partition;
                    partitionName = partition.Name;
                    break;
                }
            }
            
            if (calculatedSource == null)
            {
                throw new InvalidOperationException($"Table '{tableName}' is no longer a calculated table after model refresh.");
            }

            // Direct execution - robustness kernel handles serialization and retries
            // Update the expression
            calculatedSource.Expression = expression;

            // Save changes - robustness kernel handles retries and error classification
            // Note: DaxAutoFixService removed in Phase 5 - simplified to direct SaveChangesAsync
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Table expression for '{tableName}' updated successfully", cancellationToken);

            // Get fresh model reference
            _modelOperations.EnsureConnected();
            model = _modelOperations.GetModel();
            table = model.Tables[tableName];
            
            // Get updated expression
            var updatedExpression = string.Empty;
            foreach (var partition in table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
            {
                if (partition.Source is CalculatedPartitionSource cSource)
                {
                    updatedExpression = cSource.Expression ?? string.Empty;
                    partitionName = partition.Name;
                    break;
                }
            }

            return new
            {
                success = true,
                table = tableName,
                partition = partitionName,
                expression = updatedExpression,
                oldExpression = oldExpression,
                message = $"Table expression for '{tableName}' updated successfully"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to update table expression: {ex.Message}", ex, cancellationToken);

            throw;
        }
    }
}

