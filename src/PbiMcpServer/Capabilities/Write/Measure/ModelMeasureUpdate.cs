using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Measure;

/// <summary>
/// measure_update tool - Updates measure properties
/// </summary>
public class ModelMeasureUpdate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: MeasureValidator removed - basic parameter validation inlined, rely on TOM for business rules
    // Note: SafetyLayer removed - simplified to direct execution
    // Note: DaxAutoFixService removed in Phase 5 - replaced with direct SaveChangesAsync (robustness kernel handles retries)
    public ModelMeasureUpdate(
        IModelOperations modelOperations,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.measureUpdate";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        string? tableName = null;
        string? measureName = null;
        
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

            if (!parameters.Value.TryGetProperty("name", out var nameElement))
            {
                throw new ArgumentException("Measure name is required");
            }

            measureName = nameElement.GetString();
            if (string.IsNullOrWhiteSpace(measureName))
            {
                throw new ArgumentException("Measure name cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("properties", out var propertiesElement))
            {
                throw new ArgumentException("Properties object is required");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Updating measure '{measureName}' in table '{tableName}'", cancellationToken);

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
            var changes = new List<string>();
            var finalMeasureName = measureName; // Track the final name (may change if renamed)

            // Direct execution - robustness kernel handles serialization and retries
            // Update name if provided
            if (propertiesElement.TryGetProperty("name", out var newNameElement))
            {
                var newName = newNameElement.GetString();
                if (!string.IsNullOrWhiteSpace(newName) && newName != measureName)
                {
                    // Basic parameter validation done - rely on TOM for business rule validation
                    if (table.Measures.Contains(newName))
                    {
                        throw new InvalidOperationException($"Measure '{newName}' already exists in table '{tableName}'");
                    }
                    measure.Name = newName;
                    finalMeasureName = newName; // Update final name if renamed
                    changes.Add($"name: '{measureName}' -> '{newName}'");
                }
            }

            // Update expression if provided
            if (propertiesElement.TryGetProperty("expression", out var exprElement))
            {
                var expression = exprElement.GetString();
                if (!string.IsNullOrWhiteSpace(expression))
                {
                    // Strip "MeasureName = " prefix if agent sent definition-format DAX
                    var effectiveName = finalMeasureName ?? measureName;
                    if (!string.IsNullOrWhiteSpace(effectiveName))
                    {
                        var prefix = effectiveName + " =";
                        if (expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            expression = expression.Substring(prefix.Length).TrimStart();
                            if (_logger != null)
                                await _logger.LogWarningAsync(
                                    $"Stripped '{effectiveName} =' prefix from expression — agents should send body-only DAX.",
                                    cancellationToken);
                        }
                    }

                    // ABIS Rules Integration: Validate operation against architectural boundaries
                    if (_unifiedRuleValidation != null)
                    {
                        var modelMetadata = new ModelMetadata
                        {
                            HasExistingTables = model.Tables.Count > 0,
                            HasExistingColumns = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                                .Any(t => t.Columns.Count > 0)
                        };
                        
                        var operationContext = new OperationContext
                        {
                            OperationType = OperationType.UpdateMeasure,
                            Expression = expression,
                            TableName = tableName,
                            MeasureName = measureName,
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
                                    $"Measure update blocked by architectural rules: {errorMessage}",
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
                    
                    // Basic parameter validation done - rely on TOM for business rule validation
                    measure.Expression = expression;
                    changes.Add("expression: updated");
                }
            }

            // Update format string if provided (accept both camelCase and snake_case)
            if (propertiesElement.TryGetProperty("formatString", out var formatElement) 
                || propertiesElement.TryGetProperty("format_string", out formatElement))
            {
                var formatString = formatElement.ValueKind == JsonValueKind.Null 
                    ? null 
                    : formatElement.GetString();
                measure.FormatString = formatString;
                changes.Add("formatString: updated");
            }

            // Update description if provided
            if (propertiesElement.TryGetProperty("description", out var descElement))
            {
                var description = descElement.ValueKind == JsonValueKind.Null 
                    ? null 
                    : descElement.GetString();
                measure.Description = description;
                changes.Add("description: updated");
            }

            // Update display folder if provided (accept both camelCase and snake_case)
            if (propertiesElement.TryGetProperty("displayFolder", out var folderElement)
                || propertiesElement.TryGetProperty("display_folder", out folderElement))
            {
                var displayFolder = folderElement.ValueKind == JsonValueKind.Null 
                    ? null 
                    : folderElement.GetString();
                measure.DisplayFolder = displayFolder;
                changes.Add("displayFolder: updated");
            }

            // Update isHidden if provided
            if (propertiesElement.TryGetProperty("isHidden", out var hiddenElement))
            {
                measure.IsHidden = hiddenElement.GetBoolean();
                changes.Add($"isHidden: {measure.IsHidden}");
            }

            if (changes.Count == 0)
            {
                throw new ArgumentException("No valid properties to update");
            }

            // Get expression if it was updated
            string? updatedExpression = null;
            if (propertiesElement.TryGetProperty("expression", out var updatedExprElement))
            {
                updatedExpression = updatedExprElement.GetString();
            }

            // Save changes - robustness kernel handles retries and error classification
            // Note: DaxAutoFixService removed in Phase 5 - simplified to direct SaveChangesAsync
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Measure '{measure.Name}' updated successfully. Changes: {string.Join(", ", changes)}", cancellationToken);

            // Get fresh model reference
            _modelOperations.EnsureConnected();
            model = _modelOperations.GetModel();
            
            // Verify table exists (should always exist after successful update, but check for safety)
            if (!model.Tables.Contains(tableName))
            {
                var availableTables = string.Join(", ", model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>().Select(t => $"'{t.Name}'"));
                throw new InvalidOperationException(
                    $"Table '{tableName}' not found after measure update. Available tables: {availableTables}");
            }
            
            table = model.Tables[tableName];
            
            // Use finalMeasureName in case the measure was renamed
            measure = table.Measures[finalMeasureName];
            return new
            {
                success = true,
                table = tableName,
                measure = new
                {
                    name = measure.Name,
                    expression = measure.Expression,
                    formatString = measure.FormatString,
                    description = measure.Description,
                    displayFolder = measure.DisplayFolder,
                    isHidden = measure.IsHidden
                },
                changes = changes,
                message = $"Measure '{measure.Name}' updated successfully"
            };
        }
        catch (ArgumentException)
        {
            // Don't wrap validation errors (ArgumentException) - rethrow as-is
            throw;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to update measure: {ex.Message}", ex, cancellationToken);

            throw;
        }
    }
}

