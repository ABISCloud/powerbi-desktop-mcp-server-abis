using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Write.Measure;

/// <summary>
/// measure_delete tool - Deletes a measure
/// </summary>
public class ModelMeasureDelete : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: SafetyLayer removed - simplified to direct execution
    public ModelMeasureDelete(
        IModelOperations modelOperations,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.measureDelete";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("table", out var tableElement))
            {
                throw new ArgumentException("Table name is required");
            }

            var tableName = tableElement.GetString();
            if (string.IsNullOrWhiteSpace(tableName))
            {
                throw new ArgumentException("Table name cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("name", out var nameElement))
            {
                throw new ArgumentException("Measure name is required");
            }

            var measureName = nameElement.GetString();
            if (string.IsNullOrWhiteSpace(measureName))
            {
                throw new ArgumentException("Measure name cannot be empty");
            }

            // CRITICAL: Require explicit confirmation for delete operations
            if (!parameters.Value.TryGetProperty("confirm", out var confirmElement))
            {
                throw new ArgumentException("Delete operations require explicit confirmation. Set 'confirm: true' in parameters.");
            }

            var confirm = confirmElement.GetBoolean();
            if (!confirm)
            {
                throw new ArgumentException("Delete operations require 'confirm: true'. Set 'confirm: true' in parameters to proceed.");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Deleting measure '{measureName}' from table '{tableName}'", cancellationToken);

            // ABIS Rules Integration: Check model health (RULE ZERO)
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
                    OperationType = OperationType.DeleteMeasure,
                    TableName = tableName,
                    MeasureName = measureName,
                    ModelMetadata = modelMetadata
                };
                
                var validationResult = await _unifiedRuleValidation.ValidateAsync(
                    operationContext,
                    workspaceRules: null,
                    cancellationToken);
                
                if (!validationResult.CanProceed || validationResult.IsBlocked)
                {
                    var errorMessage = validationResult.CriticalErrors.Count > 0
                        ? string.Join("\n", validationResult.CriticalErrors)
                        : "Operation blocked by architectural rules (RULE ZERO: Model health)";
                    
                    if (_logger != null)
                    {
                        await _logger.LogErrorAsync(
                            $"Measure deletion blocked by architectural rules: {errorMessage}",
                            cancellationToken: cancellationToken);
                    }
                    
                    throw new InvalidOperationException(errorMessage);
                }
            }

            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();

            // Verify table still exists after refresh (refresh might have changed model state)
            if (!model.Tables.Contains(tableName))
            {
                var availableTables = string.Join(", ", model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>().Select(t => $"'{t.Name}'"));
                throw new InvalidOperationException(
                    $"Table '{tableName}' not found after model refresh. Available tables: {availableTables}");
            }

            var table = model.Tables[tableName];

            if (!table.Measures.Contains(measureName))
            {
                throw new InvalidOperationException($"Measure '{measureName}' not found in table '{tableName}'");
            }

            var measure = table.Measures[measureName];
            var expression = measure.Expression;

            // Direct execution - robustness kernel handles serialization and retries
            table.Measures.Remove(measure);

            // Save changes
            await _modelOperations.SaveChangesAsync(cancellationToken);
            
            // Refresh model after save to sync with Desktop
            _modelOperations.RefreshModel();

            if (_logger != null)
                await _logger.LogInfoAsync($"Measure '{measureName}' deleted successfully from table '{tableName}'", cancellationToken);

            return new
            {
                success = true,
                table = tableName,
                measure = measureName,
                message = $"Measure '{measureName}' deleted successfully from table '{tableName}'"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to delete measure: {ex.Message}", ex, cancellationToken);
            
            throw;
        }
    }
}

