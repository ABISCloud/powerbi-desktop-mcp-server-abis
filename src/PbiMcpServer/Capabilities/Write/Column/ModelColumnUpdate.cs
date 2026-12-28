using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Write.Column;

/// <summary>
/// column_update tool - Updates column properties
/// </summary>
public class ModelColumnUpdate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: ColumnValidator removed - basic parameter validation inlined, rely on TOM for business rules
    // Note: SafetyLayer removed - simplified to direct execution
    public ModelColumnUpdate(
        IModelOperations modelOperations,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.columnUpdate";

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

            if (!parameters.Value.TryGetProperty("properties", out var propertiesElement))
            {
                throw new ArgumentException("Properties object is required");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Updating column '{columnName}' in table '{tableName}'", cancellationToken);

            // Verify we're connected to the correct model
            if (_modelOperations is ModelOperationsService modelOps)
            {
                modelOps.VerifyConnectedModel();
            }

            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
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
            var changes = new List<string>();

            // Check if table is a calculated table
            bool isCalculatedTable = table.Partitions.Count > 0 && 
                table.Partitions[0].Source is CalculatedPartitionSource;
            
            // Get existing column names for uniqueness check
            var existingColumns = table.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>()
                .Select(c => c.Name)
                .ToList();
            
            // Prepare metadata for rule validation
            var modelMetadata = new ModelMetadata
            {
                HasExistingTables = model.Tables.Count > 0,
                HasExistingColumns = model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                    .Any(t => t.Columns.Count > 0),
                TableIsCalculated = new Dictionary<string, bool> { { tableName, isCalculatedTable } },
                TableColumns = new Dictionary<string, List<string>> { { tableName, existingColumns } }
            };
            
            // Extract properties to update for validation
            string? newName = null;
            string? newDataType = null;
            string? newExpression = null;
            
            if (propertiesElement.TryGetProperty("name", out var newNameElement))
            {
                newName = newNameElement.GetString();
            }
            
            if (propertiesElement.TryGetProperty("dataType", out var dataTypeElement))
            {
                newDataType = dataTypeElement.GetString();
            }
            
            if (propertiesElement.TryGetProperty("expression", out var exprElement) && column is Microsoft.AnalysisServices.Tabular.CalculatedColumn)
            {
                newExpression = exprElement.GetString();
            }
            
            // Early validation (RULE D, E) - before any updates
            if (_unifiedRuleValidation != null)
            {
                var earlyContext = new OperationContext
                {
                    OperationType = OperationType.UpdateColumn,
                    TableName = tableName,
                    ColumnName = newName ?? columnName, // Use new name if provided, otherwise current
                    DataType = newDataType,
                    Expression = null, // Not validating expression yet
                    ModelMetadata = modelMetadata
                };
                
                var earlyValidationResult = await _unifiedRuleValidation.ValidateAsync(
                    earlyContext,
                    workspaceRules: parameters,
                    cancellationToken);
                
                if (!earlyValidationResult.CanProceed || earlyValidationResult.IsBlocked)
                {
                    var errorMessage = earlyValidationResult.CriticalErrors.Count > 0
                        ? string.Join("\n", earlyValidationResult.CriticalErrors)
                        : "Operation blocked by architectural rules (RULE D/E: Input validation)";
                    
                    if (_logger != null)
                    {
                        await _logger.LogErrorAsync(
                            $"Column update blocked by early validation rules: {errorMessage}",
                            cancellationToken: cancellationToken);
                    }
                    
                    throw new InvalidOperationException(errorMessage);
                }
            }
            
            // Expression validation (RULE ZERO, FOUR, EIGHT) - if expression is being updated
            if (_unifiedRuleValidation != null && !string.IsNullOrWhiteSpace(newExpression))
            {
                var expressionContext = new OperationContext
                {
                    OperationType = OperationType.UpdateColumn,
                    Expression = newExpression,
                    TableName = tableName,
                    ColumnName = newName ?? columnName,
                    DataType = newDataType ?? column.DataType.ToString(),
                    ModelMetadata = modelMetadata,
                    UserOptInForMediumRisk = parameters.Value.TryGetProperty("userOptInForMediumRisk", out var optInElement) 
                        && (optInElement.ValueKind == JsonValueKind.True || 
                            (optInElement.ValueKind == JsonValueKind.String && 
                             optInElement.GetString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true))
                };
                
                var validationResult = await _unifiedRuleValidation.ValidateAsync(
                    expressionContext,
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
                            $"Column update blocked by architectural rules: {errorMessage}",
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
                    newExpression = validationResult.FixedExpression;
                }
            }
            
            // Use safety layer to check and execute
            // Direct execution - robustness kernel handles serialization and retries
            // If updating a column in a calculated table and it's not already a CalculatedTableColumn,
            // we need to ensure SourceColumn is set (but we can't convert column types, so just verify)
            if (isCalculatedTable && column is CalculatedTableColumn calcTableCol)
            {
                // Ensure SourceColumn is set (it should already be set, but verify)
                if (string.IsNullOrEmpty(calcTableCol.SourceColumn))
                {
                    calcTableCol.SourceColumn = columnName;
                    changes.Add("SourceColumn: set");
                }
            }
            // Update name if provided
            if (newName != null && !string.IsNullOrWhiteSpace(newName) && newName != columnName)
            {
                // Basic parameter validation done - rely on TOM for business rule validation
                if (table.Columns.Contains(newName))
                {
                    throw new InvalidOperationException($"Column '{newName}' already exists in table '{tableName}'");
                }
                column.Name = newName;
                changes.Add($"name: '{columnName}' -> '{newName}'");
            }

            // Update data type if provided
            if (newDataType != null && !string.IsNullOrWhiteSpace(newDataType))
            {
                if (Enum.TryParse<DataType>(newDataType, true, out var dataType))
                {
                    column.DataType = dataType;
                    changes.Add($"dataType: {newDataType}");
                }
            }

            // Update expression if provided (for calculated columns)
            if (!string.IsNullOrWhiteSpace(newExpression) && column is Microsoft.AnalysisServices.Tabular.CalculatedColumn calcColumn)
            {
                calcColumn.Expression = newExpression;
                changes.Add("expression: updated");
            }

            // Update description if provided
            if (propertiesElement.TryGetProperty("description", out var descElement))
            {
                var description = descElement.ValueKind == JsonValueKind.Null 
                    ? null 
                    : descElement.GetString();
                column.Description = description;
                changes.Add("description: updated");
            }

            // Update format string if provided
            if (propertiesElement.TryGetProperty("formatString", out var formatElement))
            {
                var formatString = formatElement.ValueKind == JsonValueKind.Null 
                    ? null 
                    : formatElement.GetString();
                column.FormatString = formatString;
                changes.Add("formatString: updated");
            }

            // Update isHidden if provided
            if (propertiesElement.TryGetProperty("isHidden", out var hiddenElement))
            {
                column.IsHidden = hiddenElement.GetBoolean();
                changes.Add($"isHidden: {column.IsHidden}");
            }

            // Update sort-by column if provided. Both spellings are accepted: "sortByColumn" mirrors the TOM
            // property name, "sortByColumnName" mirrors how the value is expressed (a column name).
            if (TryGetSortByColumnProperty(propertiesElement, out var sortByElement))
            {
                if (sortByElement.ValueKind == JsonValueKind.Null)
                {
                    column.SortByColumn = null;
                    changes.Add("sortByColumn: cleared");
                }
                else
                {
                    var sortByColumnName = sortByElement.GetString();
                    if (string.IsNullOrWhiteSpace(sortByColumnName))
                    {
                        column.SortByColumn = null;
                        changes.Add("sortByColumn: cleared");
                    }
                    else
                    {
                        if (!table.Columns.Contains(sortByColumnName))
                        {
                            throw new InvalidOperationException(
                                $"Sort-by column '{sortByColumnName}' not found in table '{tableName}'. " +
                                "A column can only be sorted by another column in the same table.");
                        }

                        var sortByColumn = table.Columns[sortByColumnName];
                        if (ReferenceEquals(sortByColumn, column))
                        {
                            throw new InvalidOperationException(
                                $"Column '{column.Name}' cannot be sorted by itself.");
                        }

                        column.SortByColumn = sortByColumn;
                        changes.Add($"sortByColumn: '{sortByColumn.Name}'");
                    }
                }
            }

            if (changes.Count == 0)
            {
                throw new ArgumentException(
                    "No valid properties to update. Supported properties: name, dataType, expression " +
                    "(calculated columns only), description, formatString, isHidden, sortByColumn.");
            }

            // Save changes
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Column '{column.Name}' updated successfully. Changes: {string.Join(", ", changes)}", cancellationToken);

            return new
            {
                success = true,
                table = tableName,
                column = new
                {
                    name = column.Name,
                    dataType = column.DataType.ToString(),
                    isCalculated = column is Microsoft.AnalysisServices.Tabular.CalculatedColumn,
                    expression = column is Microsoft.AnalysisServices.Tabular.CalculatedColumn calc ? calc.Expression : null,
                    description = column.Description,
                    formatString = column.FormatString,
                    isHidden = column.IsHidden,
                    sortByColumn = column.SortByColumn?.Name
                },
                changes = changes,
                message = $"Column '{column.Name}' updated successfully"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to update column: {ex.Message}", ex, cancellationToken);

            throw;
        }
    }

    /// <summary>
    /// Reads the sort-by column property under either accepted spelling.
    /// </summary>
    private static bool TryGetSortByColumnProperty(JsonElement propertiesElement, out JsonElement value)
    {
        return propertiesElement.TryGetProperty("sortByColumn", out value)
            || propertiesElement.TryGetProperty("sortByColumnName", out value);
    }
}

