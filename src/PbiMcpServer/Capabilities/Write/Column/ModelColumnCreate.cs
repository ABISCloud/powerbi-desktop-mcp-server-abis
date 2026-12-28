using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Column;

/// <summary>
/// column_create tool - Creates a new column in a table
/// </summary>
public class ModelColumnCreate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;

    // Note: ColumnValidator removed - basic parameter validation inlined, rely on TOM for business rules
    // Note: SafetyLayer removed - simplified to direct execution
    public ModelColumnCreate(
        IModelOperations modelOperations,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
    }

    public string Name => "model.columnCreate";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        string? tableName = null;
        string? columnName = null;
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
            tableName = tableName.Trim();

            if (!parameters.Value.TryGetProperty("name", out var nameElement))
            {
                throw new ArgumentException("Column name is required");
            }

            columnName = nameElement.GetString();
            if (string.IsNullOrWhiteSpace(columnName))
            {
                throw new ArgumentException("Column name cannot be empty");
            }
            columnName = columnName.Trim();

            if (!parameters.Value.TryGetProperty("dataType", out var dataTypeElement))
            {
                throw new ArgumentException("Data type is required");
            }

            var dataTypeStr = dataTypeElement.GetString();
            if (string.IsNullOrWhiteSpace(dataTypeStr))
            {
                throw new ArgumentException("Data type cannot be empty");
            }

            // Early rule validation (before TOM operations) - RULE D and E
            if (_unifiedRuleValidation != null)
            {
                // Get model metadata for early validation
                _modelOperations.RefreshModel();
                _modelOperations.EnsureConnected();
                var modelForEarlyValidation = _modelOperations.GetModel();
                
                // Check if target table exists and get metadata
                bool isCalculatedTable = false;
                var existingColumns = new List<string>();
                if (modelForEarlyValidation.Tables.Contains(tableName))
                {
                    var targetTable = modelForEarlyValidation.Tables[tableName];
                    isCalculatedTable = targetTable.Partitions.Count > 0 &&
                                       targetTable.Partitions[0].Source is Microsoft.AnalysisServices.Tabular.CalculatedPartitionSource;
                    existingColumns = targetTable.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>()
                        .Select(c => c.Name)
                        .ToList();
                }
                
                var earlyModelMetadata = new ModelMetadata
                {
                    HasExistingTables = modelForEarlyValidation.Tables.Count > 0,
                    HasExistingColumns = modelForEarlyValidation.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                        .Any(t => t.Columns.Count > 0),
                    TableIsCalculated = new Dictionary<string, bool> { { tableName, isCalculatedTable } },
                    TableColumns = new Dictionary<string, List<string>> { { tableName, existingColumns } }
                };
                
                // Early validation context (before expression processing)
                var earlyContext = new OperationContext
                {
                    OperationType = OperationType.CreateColumn,
                    TableName = tableName,
                    ColumnName = columnName,
                    DataType = dataTypeStr,
                    Expression = null, // Not yet processed
                    ModelMetadata = earlyModelMetadata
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
                            $"Column creation blocked by early validation rules: {errorMessage}",
                            cancellationToken: cancellationToken);
                    }
                    
                    throw new InvalidOperationException(errorMessage);
                }
            }

            // Basic parameter validation done - rely on TOM for business rule validation (length, characters, reserved names)

            // Parse data type - map common names to TOM enum values
            var dataType = MapDaxTypeToTomDataType(dataTypeStr);

            // Check for expression (calculated column)
            if (parameters.Value.TryGetProperty("expression", out var exprElement))
            {
                expression = exprElement.GetString();
                
                // ABIS Rules Integration: Validate operation against architectural boundaries
                if (_unifiedRuleValidation != null)
                {
                    // Get model metadata for risk classification and rule validation
                    _modelOperations.RefreshModel();
                    _modelOperations.EnsureConnected();
                    var modelForValidation = _modelOperations.GetModel();
                    
                    // Check if target table is a calculated table
                    bool isCalculatedTable = false;
                    if (modelForValidation.Tables.Contains(tableName))
                    {
                        var targetTable = modelForValidation.Tables[tableName];
                        isCalculatedTable = targetTable.Partitions.Count > 0 &&
                                           targetTable.Partitions[0].Source is Microsoft.AnalysisServices.Tabular.CalculatedPartitionSource;
                    }
                    
                    // Get existing column names for uniqueness check
                    var existingColumns = new List<string>();
                    if (modelForValidation.Tables.Contains(tableName))
                    {
                        var targetTable = modelForValidation.Tables[tableName];
                        existingColumns = targetTable.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>()
                            .Select(c => c.Name)
                            .ToList();
                    }
                    
                    var modelMetadata = new ModelMetadata
                    {
                        HasExistingTables = modelForValidation.Tables.Count > 0,
                        HasExistingColumns = modelForValidation.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>()
                            .Any(t => t.Columns.Count > 0),
                        TableIsCalculated = new Dictionary<string, bool> { { tableName, isCalculatedTable } },
                        TableColumns = new Dictionary<string, List<string>> { { tableName, existingColumns } }
                    };
                    
                    // Create operation context with enhanced metadata
                    var operationContext = new OperationContext
                    {
                        OperationType = OperationType.CreateColumn,
                        Expression = expression,
                        TableName = tableName,
                        ColumnName = columnName,
                        DataType = dataTypeStr,
                        ModelMetadata = modelMetadata,
                        UserOptInForMediumRisk = parameters.Value.TryGetProperty("userOptInForMediumRisk", out var optInElement) 
                            && (optInElement.ValueKind == JsonValueKind.True || 
                                (optInElement.ValueKind == JsonValueKind.String && 
                                 optInElement.GetString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true))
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
                                $"Column creation blocked by architectural rules: {errorMessage}",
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
                
            }

            var description = parameters.Value.TryGetProperty("description", out var descElement) 
                ? descElement.GetString() 
                : null;

            var isHidden = parameters.Value.TryGetProperty("isHidden", out var hiddenElement) 
                && hiddenElement.ValueKind == JsonValueKind.True;

            if (_logger != null)
            {
                var logMsg = expression != null 
                    ? $"Creating calculated column '{columnName}' in table '{tableName}'"
                    : $"Creating column '{columnName}' in table '{tableName}'";
                await _logger.LogInfoAsync(logMsg, cancellationToken);
            }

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
                var availableTables = string.Join(
                    ", ",
                    model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>().Select(t => $"'{t.Name}'"));
                throw new InvalidOperationException($"Table '{tableName}' not found. Available tables: {availableTables}");
            }

            var table = model.Tables[tableName];

            if (table.Columns.Contains(columnName))
            {
                throw new InvalidOperationException($"Column '{columnName}' already exists in table '{tableName}'");
            }

            // Direct execution - robustness kernel handles serialization and retries
            Microsoft.AnalysisServices.Tabular.Column column;
            
            if (expression != null)
            {
                // Create calculated column
                var calcColumn = new Microsoft.AnalysisServices.Tabular.CalculatedColumn
                {
                    Name = columnName,
                    DataType = dataType,
                    Expression = expression,
                    Description = description,
                    IsHidden = isHidden
                };
                column = calcColumn;
            }
            else
            {
                // Check if table is a calculated table (has CalculatedPartitionSource)
                bool isCalculatedTable = table.Partitions.Count > 0 && 
                    table.Partitions[0].Source is CalculatedPartitionSource;

                if (isCalculatedTable)
                {
                    // Create calculated table column with SourceColumn property
                    var calcTableColumn = new Microsoft.AnalysisServices.Tabular.CalculatedTableColumn
                    {
                        Name = columnName,
                        DataType = dataType,
                        Description = description,
                        SourceColumn = columnName,  // TOM convention: SourceColumn = column name
                        IsHidden = isHidden
                    };
                    column = calcTableColumn;
                }
                else
                {
                    // Create regular data column
                    var dataColumn = new Microsoft.AnalysisServices.Tabular.DataColumn
                    {
                        Name = columnName,
                        DataType = dataType,
                        Description = description,
                        IsHidden = isHidden
                    };
                    column = dataColumn;
                }
            }

            table.Columns.Add(column);

            // Save changes
            await _modelOperations.SaveChangesAsync(cancellationToken);
            
            // CRITICAL: Wait for Power BI Desktop's QueryStalenessEvaluator to sync
            // QueryStalenessEvaluator runs asynchronously when model changes and needs time
            // to update its internal query name mapping (queryOriginalNameToRuntimeIdMap)
            // Without this delay, Power BI Desktop may throw "Sequence contains no elements"
            // when it tries to evaluate query staleness while the mapping is incomplete
            await Task.Delay(TimeSpan.FromMilliseconds(600), cancellationToken);
            
            // Refresh model to ensure state is synced
            _modelOperations.RefreshModel();
            
            // Additional delay after refresh to ensure QueryStalenessEvaluator is fully synced
            await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Column '{columnName}' created successfully in table '{tableName}'", cancellationToken);

            // Get fresh reference to the table and column after saving
            var refreshedModel = _modelOperations.GetModel();
            if (!refreshedModel.Tables.Contains(tableName))
            {
                throw new InvalidOperationException($"Table '{tableName}' not found after column creation");
            }
            
            var refreshedTable = refreshedModel.Tables[tableName];
            if (!refreshedTable.Columns.Contains(columnName))
            {
                throw new InvalidOperationException($"Column '{columnName}' was not found in table '{tableName}' after creation");
            }
            
            var createdColumn = refreshedTable.Columns[columnName];
            return new
            {
                success = true,
                table = tableName,
                column = new
                {
                    name = createdColumn.Name,
                    dataType = createdColumn.DataType.ToString(),
                    isCalculated = createdColumn is CalculatedColumn,
                    expression = createdColumn is Microsoft.AnalysisServices.Tabular.CalculatedColumn calc ? calc.Expression : null,
                    description = createdColumn.Description,
                    isHidden = createdColumn.IsHidden
                },
                message = $"Column '{columnName}' created successfully in table '{tableName}'"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to create column: {ex.Message}", ex, cancellationToken);

            throw;
        }
    }

    /// <summary>
    /// Maps common DAX data type names to TOM DataType enum values
    /// </summary>
    private DataType MapDaxTypeToTomDataType(string daxType)
    {
        return daxType.ToUpperInvariant() switch
        {
            "INTEGER" or "INT64" => DataType.Int64,
            "DOUBLE" or "DECIMAL" => DataType.Double,
            "STRING" or "TEXT" => DataType.String,
            "BOOLEAN" or "BOOL" => DataType.Boolean,
            "DATETIME" or "DATE" => DataType.DateTime,
            "CURRENCY" => DataType.Double, // Currency maps to Double in TOM
            _ => Enum.TryParse<DataType>(daxType, true, out var parsedType) 
                ? parsedType 
                : throw new ArgumentException($"Invalid data type: {daxType}. Valid types: INTEGER, INT64, DOUBLE, DECIMAL, STRING, TEXT, BOOLEAN, BOOL, DATETIME, DATE, CURRENCY, or TOM enum values (Int64, Double, String, DateTime, Date, Boolean, Decimal, Currency)")
        };
    }
}

