using System.Collections.Generic;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Measure;

/// <summary>
/// measure_create tool - Creates a new measure
/// </summary>
public class ModelMeasureCreate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: MeasureValidator removed - basic parameter validation inlined, rely on TOM for business rules
    // Note: SafetyLayer removed - simplified to direct execution
    // Note: DaxAutoFixService removed in Phase 5 - replaced with direct SaveChangesAsync (robustness kernel handles retries)
    public ModelMeasureCreate(
        IModelOperations modelOperations,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.measureCreate";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        string? tableName = null;
        string? measureName = null;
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

            if (!parameters.Value.TryGetProperty("name", out var nameElement))
            {
                throw new ArgumentException("Measure name is required");
            }

            measureName = nameElement.GetString();
            if (string.IsNullOrWhiteSpace(measureName))
            {
                throw new ArgumentException("Measure name cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("expression", out var expressionElement))
            {
                throw new ArgumentException("DAX expression is required");
            }

            expression = expressionElement.GetString();
            if (string.IsNullOrWhiteSpace(expression))
            {
                throw new ArgumentException("DAX expression cannot be empty");
            }

            // Strip "MeasureName = " prefix if the agent sent definition-format DAX instead of body-only.
            // Without this, TOM stores "New Users = New Users = SUM(...)" because it prepends the name itself.
            if (!string.IsNullOrWhiteSpace(measureName))
            {
                var prefix = measureName + " =";
                if (expression.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    expression = expression.Substring(prefix.Length).TrimStart();
                    if (_logger != null)
                        await _logger.LogWarningAsync(
                            $"Stripped '{measureName} =' prefix from expression — agents should send body-only DAX.",
                            cancellationToken);
                }
            }

            // ABIS Rules Integration: Validate operation against architectural boundaries
            if (_unifiedRuleValidation != null)
            {
                // Get model metadata for validation
                _modelOperations.RefreshModel();
                _modelOperations.EnsureConnected();
                var modelForValidation = _modelOperations.GetModel();
                var modelMetadata = new ModelMetadata
                {
                    HasExistingTables = modelForValidation.Tables.Count > 0,
                    HasExistingColumns = modelForValidation.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                        .Any(t => t.Columns.Count > 0)
                };
                
                // Create operation context
                var operationContext = new OperationContext
                {
                    OperationType = OperationType.CreateMeasure,
                    Expression = expression,
                    MeasureName = measureName,
                    TableName = tableName,
                    ModelMetadata = modelMetadata,
                    UserOptInForMediumRisk = false // Measures don't use risk classification
                };
                
                // Validate against architectural rules
                var validationResult = await _unifiedRuleValidation.ValidateAsync(
                    operationContext,
                    workspaceRules: parameters,
                    cancellationToken);
                
                if (!validationResult.CanProceed || validationResult.IsBlocked)
                {
                    // Architectural boundary enforced - operation blocked
                    var errorMessage = validationResult.CriticalErrors.Count > 0
                        ? string.Join("\n", validationResult.CriticalErrors)
                        : "Operation blocked by architectural rules";
                    
                    if (_logger != null)
                    {
                        await _logger.LogErrorAsync(
                            $"Measure creation blocked by architectural rules: {errorMessage}",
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

            // Basic parameter validation done - rely on TOM for business rule validation (length, characters, reserved names)

            var formatString = (parameters.Value.TryGetProperty("formatString", out var formatElement) 
                    || parameters.Value.TryGetProperty("format_string", out formatElement))
                ? formatElement.GetString() 
                : null;

            var description = parameters.Value.TryGetProperty("description", out var descElement) 
                ? descElement.GetString() 
                : null;

            var displayFolder = (parameters.Value.TryGetProperty("displayFolder", out var folderElement) 
                    || parameters.Value.TryGetProperty("display_folder", out folderElement))
                ? folderElement.GetString() 
                : null;

            if (_logger != null)
                await _logger.LogInfoAsync($"Creating measure '{measureName}' in table '{tableName}'", cancellationToken);

            // CRITICAL: Get model first to check for stale references
            // Then refresh to ensure we have the latest state before checking measure existence
            // This prevents false positives from stale model references, especially with DirectQuery tables
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();

            // Check if table exists - refresh model if needed
            if (!model.Tables.Contains(tableName))
            {
                // Try refreshing the model reference in case it's stale
                _modelOperations.RefreshModel();
                _modelOperations.EnsureConnected();
                model = _modelOperations.GetModel();
                
                if (!model.Tables.Contains(tableName))
                {
                    // List available tables for better error message
                    var availableTables = string.Join(", ", model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>().Select(t => $"'{t.Name}'"));
                    throw new InvalidOperationException(
                        $"Table '{tableName}' not found. Available tables: {availableTables}");
                }
            }

            // CRITICAL: Force refresh model before checking measure existence to ensure we have the latest state
            // This prevents false positives from stale model references, especially with DirectQuery tables
            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
            model = _modelOperations.GetModel();

            // Verify table still exists after refresh (refresh might have changed model state)
            if (!model.Tables.Contains(tableName))
            {
                var availableTables = string.Join(", ", model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>().Select(t => $"'{t.Name}'"));
                throw new InvalidOperationException(
                    $"Table '{tableName}' not found after model refresh. Available tables: {availableTables}");
            }

            var table = model.Tables[tableName];

            // Check if measure already exists (using fresh model reference)
            if (table.Measures.Contains(measureName))
            {
                var existingMeasure = table.Measures[measureName];
                throw new InvalidOperationException(
                    $"Measure '{measureName}' already exists in table '{tableName}'. " +
                    $"Use 'measure_update' tool to modify existing measures. " +
                    $"Current expression: {existingMeasure.Expression}");
            }

            // Check if a column with the same name exists (TOM rejects measures that share a name with a column in the same table)
            if (table.Columns.Contains(measureName))
            {
                var suggestedName = $"Total {measureName}";
                if (table.Columns.Contains(suggestedName) || table.Measures.Contains(suggestedName))
                    suggestedName = $"Sum of {measureName}";
                if (table.Columns.Contains(suggestedName) || table.Measures.Contains(suggestedName))
                    suggestedName = $"{measureName} Measure";

                throw new InvalidOperationException(
                    $"NAME COLLISION — retry immediately with name: '{suggestedName}'. " +
                    $"Column '{measureName}' already exists in table '{tableName}'. " +
                    $"Measures and columns share the same name namespace in TOM.");
            }

            // Direct execution - robustness kernel handles serialization and retries
            // Create new measure
            var isHidden = parameters.Value.TryGetProperty("isHidden", out var hiddenElement) 
                && hiddenElement.ValueKind == JsonValueKind.True;
            
            var measure = new Microsoft.AnalysisServices.Tabular.Measure
            {
                Name = measureName,
                Expression = expression,
                FormatString = formatString,
                Description = description,
                DisplayFolder = displayFolder,
                IsHidden = isHidden
            };

            // Fix #4: Add Annotations to Help Prevent Deletion
            // NOTE: These help but do NOT guarantee persistence in PBIP
            measure.Annotations.Add(new Microsoft.AnalysisServices.Tabular.Annotation { Name = "pbi:keep", Value = "true" });
            measure.Annotations.Add(new Microsoft.AnalysisServices.Tabular.Annotation { Name = "pbi:sourceLineage", Value = Guid.NewGuid().ToString() });

            table.Measures.Add(measure);

            // Save changes - robustness kernel handles retries and error classification
            // Note: DaxAutoFixService removed in Phase 5 - simplified to direct SaveChangesAsync
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Measure '{measureName}' created successfully in table '{tableName}'", cancellationToken);

            // Get fresh model reference to access the newly created measure
            _modelOperations.EnsureConnected();
            model = _modelOperations.GetModel();
            
            // Verify table exists (should always exist after successful creation, but check for safety)
            if (!model.Tables.Contains(tableName))
            {
                var availableTables = string.Join(", ", model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>().Select(t => $"'{t.Name}'"));
                throw new InvalidOperationException(
                    $"Table '{tableName}' not found after measure creation. Available tables: {availableTables}");
            }
            
            table = model.Tables[tableName];
            
            // Verify measure exists (should always exist after successful creation, but check for safety)
            if (!table.Measures.Contains(measureName))
            {
                throw new InvalidOperationException(
                    $"Measure '{measureName}' not found in table '{tableName}' after creation. This may indicate a save issue.");
            }
            
            var createdMeasure = table.Measures[measureName];
            
            // Return response with optional PBIP warning
            return new Dictionary<string, object?>
            {
                ["success"] = true,
                ["table"] = tableName,
                ["measure"] = new Dictionary<string, object?>
                {
                    ["name"] = createdMeasure.Name,
                    ["expression"] = createdMeasure.Expression,
                    ["formatString"] = createdMeasure.FormatString,
                    ["description"] = createdMeasure.Description,
                    ["displayFolder"] = createdMeasure.DisplayFolder,
                    ["isHidden"] = createdMeasure.IsHidden
                },
                ["message"] = $"Measure '{measureName}' created successfully in table '{tableName}'"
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
                await _logger.LogErrorAsync($"Failed to create measure: {ex.Message}", ex, cancellationToken);

            throw;
        }
    }
}

