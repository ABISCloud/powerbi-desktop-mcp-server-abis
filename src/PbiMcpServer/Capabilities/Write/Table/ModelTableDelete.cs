using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Write.Table;

/// <summary>
/// table_delete tool - Deletes a table from the model
/// </summary>
public class ModelTableDelete : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: ModelingEngine removed - replaced with direct TOM operations + robustness kernel
    // Note: SafetyLayer removed - simplified to direct execution, confirmation check kept inline
    public ModelTableDelete(
        IModelOperations modelOperations,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.tableDelete";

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
                await _logger.LogInfoAsync($"Deleting table: {tableName}", cancellationToken);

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
                    OperationType = OperationType.DeleteTable,
                    TableName = tableName,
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
                            $"Table deletion blocked by architectural rules: {errorMessage}",
                            cancellationToken: cancellationToken);
                    }
                    
                    throw new InvalidOperationException(errorMessage);
                }
            }

            var model = _modelOperations.GetModel();

            if (!model.Tables.Contains(tableName))
            {
                throw new InvalidOperationException($"Table '{tableName}' not found");
            }

            var table = model.Tables[tableName];
            var columnCount = table.Columns.Count;
            var measureCount = table.Measures.Count;

            // CRITICAL: Check for relationships before deletion
            // Power BI requires all relationships to be deleted before a table can be deleted
            var relatedRelationships = model.Relationships
                .Cast<SingleColumnRelationship>()
                .Where(r => 
                    (r.FromTable != null && r.FromTable.Name == tableName) ||
                    (r.ToTable != null && r.ToTable.Name == tableName))
                .ToList();

            // Check relationships and throw error if any exist
            if (relatedRelationships.Count > 0)
            {
                var relationshipDetails = relatedRelationships
                    .Select(r => $"{r.Name} ({r.FromTable?.Name}.{r.FromColumn?.Name} -> {r.ToTable?.Name}.{r.ToColumn?.Name})")
                    .ToList();

                var relationshipList = string.Join("\n  - ", relationshipDetails);
                throw new InvalidOperationException(
                    $"Cannot delete table '{tableName}' because it has {relatedRelationships.Count} relationship(s) that reference it. " +
                    $"Please delete the following relationship(s) first:\n  - {relationshipList}\n\n" +
                    $"Use the 'relationship_delete' tool to delete each relationship before deleting the table.");
            }

            // Direct TOM operations - robustness kernel handles serialization and retries via SaveChangesAsync
            model.Tables.Remove(model.Tables[tableName]);
            
            // Save changes - robustness kernel handles serialization and retries
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Table '{tableName}' deleted successfully", cancellationToken);

            return new
            {
                success = true,
                table = tableName,
                deletedColumns = columnCount,
                deletedMeasures = measureCount,
                message = $"Table '{tableName}' deleted successfully"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to delete table: {ex.Message}", ex, cancellationToken);
            
            throw;
        }
    }
}

