using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Write.Relationship;

/// <summary>
/// relationship_delete tool - Deletes a relationship
/// </summary>
public class ModelRelationshipDelete : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly IPartitionService? _partitionService;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: SafetyLayer removed - simplified to direct execution, confirmation check kept inline
    public ModelRelationshipDelete(
        IModelOperations modelOperations,
        IPartitionService? partitionService = null,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _partitionService = partitionService;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.relationshipDelete";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("relationshipName", out var nameElement))
            {
                throw new ArgumentException("relationshipName is required");
            }

            var relationshipName = nameElement.GetString();
            if (string.IsNullOrWhiteSpace(relationshipName))
            {
                throw new ArgumentException("relationshipName cannot be empty");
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
                await _logger.LogInfoAsync($"Deleting relationship: {relationshipName}", cancellationToken);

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
                    OperationType = OperationType.DeleteRelationship,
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
                            $"Relationship deletion blocked by architectural rules: {errorMessage}",
                            cancellationToken: cancellationToken);
                    }
                    
                    throw new InvalidOperationException(errorMessage);
                }
            }

            // Refresh model and ensure connection before lookup
            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();

            // Find relationship by name (GUID) - search all relationship types
            // Try case-insensitive match first, then exact match
            var relationship = model.Relationships
                .FirstOrDefault(r => string.Equals(r.Name, relationshipName, StringComparison.OrdinalIgnoreCase))
                ?? model.Relationships
                .FirstOrDefault(r => r.Name == relationshipName);

            if (relationship == null)
            {
                // Provide helpful error with available relationship names
                var availableRelationships = model.Relationships
                    .Take(10)
                    .Select(r => r.Name)
                    .ToList();
                var availableList = availableRelationships.Count > 0 
                    ? $" Available relationship names (first 10): {string.Join(", ", availableRelationships)}"
                    : " No relationships found in model.";
                throw new InvalidOperationException($"Relationship '{relationshipName}' not found.{availableList}");
            }

            // Cast to SingleColumnRelationship to access FromTable/FromColumn properties
            var singleColumnRel = relationship as SingleColumnRelationship;
            if (singleColumnRel == null)
            {
                throw new InvalidOperationException($"Relationship '{relationshipName}' is not a single-column relationship and cannot be deleted using this method");
            }

            var fromTable = singleColumnRel.FromTable?.Name;
            var fromColumn = singleColumnRel.FromColumn?.Name;
            var toTable = singleColumnRel.ToTable?.Name;
            var toColumn = singleColumnRel.ToColumn?.Name;

            // Direct execution - robustness kernel handles serialization and retries
            model.Relationships.Remove(relationship);

            // Save changes
            await _modelOperations.SaveChangesAsync(cancellationToken);
            
            // Refresh model after save to sync with Desktop
            _modelOperations.RefreshModel();

            if (_logger != null)
                await _logger.LogInfoAsync($"Relationship '{relationshipName}' deleted successfully", cancellationToken);

            // Cooldown period before refresh to allow Power BI Desktop to process changes
            await Task.Delay(TimeSpan.FromMilliseconds(1000), cancellationToken);

            // Refresh the model after relationship deletion since relationships affect multiple tables
            if (_partitionService != null)
            {
                if (_logger != null)
                    await _logger.LogInfoAsync($"Refreshing model after relationship deletion...", cancellationToken);

                try
                {
                    var refreshResult = await _partitionService.RefreshModelAsync(cancellationToken);
                    if (refreshResult.Success)
                    {
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Model refreshed successfully after relationship deletion: {refreshResult.Message}", cancellationToken);
                    }
                    else
                    {
                        if (_logger != null)
                            await _logger.LogWarningAsync($"Model refresh completed with warnings after relationship deletion: {refreshResult.Message}", cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    // Log but don't fail the operation if refresh fails
                    if (_logger != null)
                        await _logger.LogWarningAsync($"Model refresh failed after relationship deletion: {ex.Message}. Relationship was deleted successfully.", cancellationToken);
                }
            }

            return new
            {
                success = true,
                relationship = relationshipName,
                fromTable = fromTable,
                fromColumn = fromColumn,
                toTable = toTable,
                toColumn = toColumn,
                message = $"Relationship '{relationshipName}' deleted successfully"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to delete relationship: {ex.Message}", ex, cancellationToken);
            
            throw;
        }
    }
}

