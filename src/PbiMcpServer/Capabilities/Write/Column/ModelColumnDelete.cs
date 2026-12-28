using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Write.Column;

/// <summary>
/// column_delete tool - Deletes a column from a table
/// </summary>
public class ModelColumnDelete : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: SafetyLayer removed - simplified to direct execution, confirmation check kept inline
    public ModelColumnDelete(
        IModelOperations modelOperations,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.columnDelete";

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

            if (!parameters.Value.TryGetProperty("column", out var columnElement))
            {
                throw new ArgumentException("Column name is required");
            }

            var columnName = columnElement.GetString();
            if (string.IsNullOrWhiteSpace(columnName))
            {
                throw new ArgumentException("Column name cannot be empty");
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
                await _logger.LogInfoAsync($"Deleting column '{columnName}' from table '{tableName}'", cancellationToken);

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
                    OperationType = OperationType.DeleteColumn,
                    TableName = tableName,
                    ColumnName = columnName,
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
                            $"Column deletion blocked by architectural rules: {errorMessage}",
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

            if (!table.Columns.Contains(columnName))
            {
                throw new InvalidOperationException($"Column '{columnName}' not found in table '{tableName}'");
            }

            var column = table.Columns[columnName];
            var isKey = column.IsKey;
            var isCalculated = column is Microsoft.AnalysisServices.Tabular.CalculatedColumn;

            // CRITICAL: Check for relationships before deletion
            // Power BI requires all relationships using this column to be deleted before the column can be deleted
            var relatedRelationships = model.Relationships
                .Cast<SingleColumnRelationship>()
                .Where(r => 
                    (r.FromTable != null && r.FromTable.Name == tableName && r.FromColumn != null && r.FromColumn.Name == columnName) ||
                    (r.ToTable != null && r.ToTable.Name == tableName && r.ToColumn != null && r.ToColumn.Name == columnName))
                .ToList();

            // Check relationships and throw error if any exist
            if (relatedRelationships.Count > 0)
            {
                var relationshipDetails = relatedRelationships
                    .Select(r => $"{r.Name} ({r.FromTable?.Name}.{r.FromColumn?.Name} -> {r.ToTable?.Name}.{r.ToColumn?.Name})")
                    .ToList();

                var relationshipList = string.Join("\n  - ", relationshipDetails);
                throw new InvalidOperationException(
                    $"Cannot delete column '{columnName}' from table '{tableName}' because it is used in {relatedRelationships.Count} relationship(s). " +
                    $"Please delete the following relationship(s) first:\n  - {relationshipList}\n\n" +
                    $"Use the 'relationship_delete' tool to delete each relationship before deleting the column.");
            }

            // Direct execution - robustness kernel handles serialization and retries
            table.Columns.Remove(column);

            // Save changes
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Column '{columnName}' deleted successfully from table '{tableName}'", cancellationToken);

            return new
            {
                success = true,
                table = tableName,
                column = columnName,
                wasKey = isKey,
                wasCalculated = isCalculated,
                message = $"Column '{columnName}' deleted successfully from table '{tableName}'"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to delete column: {ex.Message}", ex, cancellationToken);
            
            throw;
        }
    }
}

