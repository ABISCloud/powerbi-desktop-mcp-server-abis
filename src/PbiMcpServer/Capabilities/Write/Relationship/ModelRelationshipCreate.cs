using System.Reflection;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Validation.Relationship;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Services.Rules;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Write.Relationship;

/// <summary>
/// relationship_create tool - Creates a new relationship between tables
/// 
/// MIGRATION GUARD: Relationship creation is gated on schemaState = "materialized" for Power Query tables.
/// This prevents creating relationships when columns don't exist yet (schema pending).
/// 
/// See: cursor-docs/howto/POWER_QUERY_MIGRATION_GUIDE.md
/// </summary>
public class ModelRelationshipCreate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly IPartitionService? _partitionService;
    private readonly UnifiedRuleValidationService? _unifiedRuleValidation;
    private readonly FileLogger? _logger;
    private readonly PowerQuerySchemaMaterializationWaiter _schemaWaiter;

    // Note: RelationshipValidator and SafetyLayer removed - basic parameter validation inlined, rely on TOM for business rules
    // Note: WriteEngineService removed - simplified to direct TOM operations + robustness kernel
    public ModelRelationshipCreate(
        IModelOperations modelOperations,
        IPartitionService? partitionService = null,
        UnifiedRuleValidationService? unifiedRuleValidation = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _partitionService = partitionService;
        _unifiedRuleValidation = unifiedRuleValidation;
        _logger = logger;
        _schemaWaiter = new PowerQuerySchemaMaterializationWaiter(modelOperations, logger);
    }

    public string Name => "model.relationshipCreate";

    public async Task<object?> HandleAsync(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        // Use simplified approach (direct TOM operations + robustness kernel)
        // Note: V2 engine removed - simplified to direct TOM operations
        return await HandleV1Async(parameters, cancellationToken);
    }

    // Note: HandleV2Async removed - WriteEngineService removed in Phase 4 (simplified error handling)
    // V2 engine code removed - using simplified direct TOM operations + robustness kernel

    private async Task<object?> HandleV1Async(
        JsonElement? parameters, 
        CancellationToken cancellationToken = default)
    {
        try
        {
            if (parameters == null || !parameters.Value.TryGetProperty("fromTable", out var fromTableElement))
            {
                throw new ArgumentException("fromTable is required");
            }

            var fromTable = fromTableElement.GetString();
            if (string.IsNullOrWhiteSpace(fromTable))
            {
                throw new ArgumentException("fromTable cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("fromColumn", out var fromColumnElement))
            {
                throw new ArgumentException("fromColumn is required");
            }

            var fromColumn = fromColumnElement.GetString();
            if (string.IsNullOrWhiteSpace(fromColumn))
            {
                throw new ArgumentException("fromColumn cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("toTable", out var toTableElement))
            {
                throw new ArgumentException("toTable is required");
            }

            var toTable = toTableElement.GetString();
            if (string.IsNullOrWhiteSpace(toTable))
            {
                throw new ArgumentException("toTable cannot be empty");
            }

            if (!parameters.Value.TryGetProperty("toColumn", out var toColumnElement))
            {
                throw new ArgumentException("toColumn is required");
            }

            var toColumn = toColumnElement.GetString();
            if (string.IsNullOrWhiteSpace(toColumn))
            {
                throw new ArgumentException("toColumn cannot be empty");
            }

            // Parse optional parameters (stored as strings, will be set via reflection)
            string? cardinalityStr = null;
            if (parameters.Value.TryGetProperty("cardinality", out var cardElement))
            {
                cardinalityStr = cardElement.GetString();
                if (!string.IsNullOrWhiteSpace(cardinalityStr))
                {
                    var validCardinalities = new[] { "OneToOne", "OneToMany", "ManyToOne", "ManyToMany" };
                    if (!validCardinalities.Contains(cardinalityStr, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException($"Invalid cardinality: {cardinalityStr}. Must be one of: {string.Join(", ", validCardinalities)}");
                    }
                }
            }

            string? crossFilterDirectionStr = null;
            if (parameters.Value.TryGetProperty("crossFilterDirection", out var filterElement))
            {
                crossFilterDirectionStr = filterElement.GetString();
                if (!string.IsNullOrWhiteSpace(crossFilterDirectionStr))
                {
                    var validDirections = new[] { "Single", "Both" };
                    if (!validDirections.Contains(crossFilterDirectionStr, StringComparer.OrdinalIgnoreCase))
                    {
                        throw new ArgumentException($"Invalid cross-filter direction: {crossFilterDirectionStr}. Must be 'Single' or 'Both'");
                    }
                }
            }

            var isActive = true; // Default
            if (parameters.Value.TryGetProperty("isActive", out var activeElement))
            {
                isActive = activeElement.GetBoolean();
            }

            // Validate relationship
            // Basic parameter validation done - rely on TOM for business rule validation
            if (fromTable == toTable && fromColumn == toColumn)
            {
                throw new ArgumentException("Cannot create relationship from a column to itself");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Creating relationship from '{fromTable}'['{fromColumn}'] to '{toTable}'['{toColumn}']", cancellationToken);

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
                    OperationType = OperationType.CreateRelationship,
                    TableName = fromTable, // Use fromTable as primary table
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
                            $"Relationship creation blocked by architectural rules: {errorMessage}",
                            cancellationToken: cancellationToken);
                    }
                    
                    throw new InvalidOperationException(errorMessage);
                }
            }

            var model = _modelOperations.GetModel();

            // Verify tables exist
            if (!model.Tables.Contains(fromTable))
            {
                throw new InvalidOperationException($"Table '{fromTable}' not found");
            }

            if (!model.Tables.Contains(toTable))
            {
                throw new InvalidOperationException($"Table '{toTable}' not found");
            }

            var fromTableObj = model.Tables[fromTable];
            var toTableObj = model.Tables[toTable];

            // MIGRATION GUARD: Check schemaState for Power Query tables before allowing relationship creation
            // This prevents creating relationships when columns don't exist yet (schema pending)
            // See: cursor-docs/howto/POWER_QUERY_MIGRATION_GUIDE.md
            var fromTableDiagnostics = await _schemaWaiter.GetDiagnosticsAsync(fromTable, cancellationToken);
            var toTableDiagnostics = await _schemaWaiter.GetDiagnosticsAsync(toTable, cancellationToken);
            
            // Check if either table is a Power Query table with pending schema
            bool fromTableIsPowerQuery = fromTableObj.Partitions.Count > 0 && 
                                        fromTableObj.Partitions[0].Source is MPartitionSource;
            bool toTableIsPowerQuery = toTableObj.Partitions.Count > 0 && 
                                      toTableObj.Partitions[0].Source is MPartitionSource;
            
            if (fromTableIsPowerQuery && !fromTableDiagnostics.HasMaterializedSchema)
            {
                throw new InvalidOperationException(
                    $"Cannot create relationship: schema not materialized for table '{fromTable}'. " +
                    $"Complete Phase 2 (Desktop Commit: Open Power BI Desktop → Transform Data → Close & Apply) first. " +
                    $"Current schemaState: pending (columns not yet available).");
            }
            
            if (toTableIsPowerQuery && !toTableDiagnostics.HasMaterializedSchema)
            {
                throw new InvalidOperationException(
                    $"Cannot create relationship: schema not materialized for table '{toTable}'. " +
                    $"Complete Phase 2 (Desktop Commit: Open Power BI Desktop → Transform Data → Close & Apply) first. " +
                    $"Current schemaState: pending (columns not yet available).");
            }

            // Validate relationship using validation pipeline (provides enhanced error messages with column listings and suggestions)
            var validationContext = new RelationshipValidationContext
            {
                Model = model,
                FromTable = fromTableObj,
                ToTable = toTableObj,
                FromTableName = fromTable,
                ToTableName = toTable,
                FromColumnName = fromColumn,
                ToColumnName = toColumn,
                Cardinality = cardinalityStr,
                CrossFilterDirection = crossFilterDirectionStr,
                IsActive = isActive
            };

            // Run validation pipeline - will throw RelationshipValidationException with suggestions if validation fails
            var validationPipeline = new RelationshipValidationPipeline();
            validationPipeline.Validate(validationContext);

            // Get column objects after validation confirms they exist
            var fromColumnObj = fromTableObj.Columns[fromColumn];
            var toColumnObj = toTableObj.Columns[toColumn];
            var warnings = new List<string>();

            if (string.IsNullOrWhiteSpace(cardinalityStr))
            {
                cardinalityStr = InferCardinality(fromColumnObj, toColumnObj);
                if (_logger != null)
                    await _logger.LogInfoAsync($"Auto-detected relationship cardinality as '{cardinalityStr}'", cancellationToken);
            }

            if (string.Equals(cardinalityStr, "ManyToMany", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add("Many-to-many relationship detected. Verify bridge table strategy to avoid ambiguous filter paths.");
            }

            // Check if relationship already exists
            var existingRel = model.Relationships
                .Cast<SingleColumnRelationship>()
                .FirstOrDefault(r => 
                    r.FromTable == fromTableObj && 
                    r.FromColumn == fromColumnObj &&
                    r.ToTable == toTableObj && 
                    r.ToColumn == toColumnObj);

            if (existingRel != null)
            {
                throw new InvalidOperationException($"Relationship already exists: {existingRel.Name}");
            }

            var potentialDuplicates = model.Relationships
                .Cast<SingleColumnRelationship>()
                .Count(r =>
                    (r.FromTable == fromTableObj && r.ToTable == toTableObj) ||
                    (r.FromTable == toTableObj && r.ToTable == fromTableObj));
            if (potentialDuplicates > 0)
            {
                warnings.Add($"Detected {potentialDuplicates} existing relationship(s) between '{fromTable}' and '{toTable}'. Validate ambiguity before enabling bidirectional filters.");
            }

            // Direct execution - robustness kernel handles serialization and retries
            // Create new relationship - use reflection to set read-only properties
            // Note: FromTable, FromColumn, ToTable, ToColumn are read-only and must be set via reflection
            var relationship = new SingleColumnRelationship
            {
                IsActive = isActive
            };

            // Set read-only properties via reflection
            var relType = relationship.GetType();
            var fromTableProp = relType.GetProperty("FromTable");
            var fromColumnProp = relType.GetProperty("FromColumn");
            var toTableProp = relType.GetProperty("ToTable");
            var toColumnProp = relType.GetProperty("ToColumn");

            if (fromTableProp != null && fromTableProp.CanWrite)
                fromTableProp.SetValue(relationship, fromTableObj);
            if (fromColumnProp != null && fromColumnProp.CanWrite)
                fromColumnProp.SetValue(relationship, fromColumnObj);
            if (toTableProp != null && toTableProp.CanWrite)
                toTableProp.SetValue(relationship, toTableObj);
            if (toColumnProp != null && toColumnProp.CanWrite)
                toColumnProp.SetValue(relationship, toColumnObj);

            // Set CrossFilterDirection via reflection (may not be directly accessible)
            if (!string.IsNullOrWhiteSpace(crossFilterDirectionStr))
            {
                var crossFilterProp = relType.GetProperty("CrossFilterDirection");
                if (crossFilterProp != null && crossFilterProp.CanWrite)
                {
                    // Try to parse the enum value
                    var enumType = crossFilterProp.PropertyType;
                    if (enumType.IsEnum)
                    {
                        try
                        {
                            var enumValue = Enum.Parse(enumType, crossFilterDirectionStr, true);
                            crossFilterProp.SetValue(relationship, enumValue);
                        }
                        catch
                        {
                            if (_logger != null)
                                await _logger.LogWarningAsync($"Could not set CrossFilterDirection to '{crossFilterDirectionStr}'. Using default.", cancellationToken);
                        }
                    }
                }
            }

            // Set Cardinality via reflection (may not be directly accessible)
            if (!string.IsNullOrWhiteSpace(cardinalityStr))
            {
                var cardinalityProp = relType.GetProperty("Cardinality");
                if (cardinalityProp != null && cardinalityProp.CanWrite)
                {
                    var enumType = cardinalityProp.PropertyType;
                    if (enumType.IsEnum)
                    {
                        try
                        {
                            var enumValue = Enum.Parse(enumType, cardinalityStr, true);
                            cardinalityProp.SetValue(relationship, enumValue);
                        }
                        catch
                        {
                            if (_logger != null)
                                await _logger.LogWarningAsync($"Could not set Cardinality to '{cardinalityStr}'. Using default.", cancellationToken);
                        }
                    }
                }
            }

            model.Relationships.Add(relationship);

            // Save changes
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Relationship created successfully", cancellationToken);

            // Find the created relationship
            var createdRel = model.Relationships
                .Cast<SingleColumnRelationship>()
                .FirstOrDefault(r => 
                    r.FromTable == fromTableObj && 
                    r.FromColumn == fromColumnObj &&
                    r.ToTable == toTableObj && 
                    r.ToColumn == toColumnObj);

            // Get cardinality and crossFilterDirection via reflection
            string? createdCardinality = null;
            string? createdCrossFilter = null;
            if (createdRel != null)
            {
                var createdRelType = createdRel.GetType();
                var cardinalityProp = createdRelType.GetProperty("Cardinality");
                if (cardinalityProp != null)
                {
                    var cardValue = cardinalityProp.GetValue(createdRel);
                    createdCardinality = cardValue?.ToString();
                }
                
                var crossFilterProp = createdRelType.GetProperty("CrossFilterDirection");
                if (crossFilterProp != null)
                {
                    var filterValue = crossFilterProp.GetValue(createdRel);
                    createdCrossFilter = filterValue?.ToString();
                }
            }

            // Cooldown period before refresh to allow Power BI Desktop to process changes
            await Task.Delay(TimeSpan.FromMilliseconds(1000), cancellationToken);

            // Refresh the model after relationship creation since relationships affect multiple tables
            if (_partitionService != null)
            {
                if (_logger != null)
                    await _logger.LogInfoAsync($"Refreshing model after relationship creation...", cancellationToken);

                try
                {
                    var refreshResult = await _partitionService.RefreshModelAsync(cancellationToken);
                    if (refreshResult.Success)
                    {
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Model refreshed successfully after relationship creation: {refreshResult.Message}", cancellationToken);
                    }
                    else
                    {
                        if (_logger != null)
                            await _logger.LogWarningAsync($"Model refresh completed with warnings after relationship creation: {refreshResult.Message}", cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    // Log but don't fail the operation if refresh fails
                    if (_logger != null)
                        await _logger.LogWarningAsync($"Model refresh failed after relationship creation: {ex.Message}. Relationship was created successfully.", cancellationToken);
                }
            }

            return new
            {
                success = true,
                relationship = new
                {
                    name = createdRel?.Name,
                    fromTable = fromTable,
                    fromColumn = fromColumn,
                    toTable = toTable,
                    toColumn = toColumn,
                    cardinality = createdCardinality ?? cardinalityStr ?? "ManyToOne",
                    crossFilterDirection = createdCrossFilter ?? crossFilterDirectionStr ?? "Single",
                    isActive = createdRel?.IsActive ?? isActive
                },
                warnings,
                message = $"Relationship created successfully"
            };
        }
        catch (RelationshipValidationException ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Relationship validation failed: {ex.Message}", ex, cancellationToken);

            return new
            {
                success = false,
                isError = true,
                error = new
                {
                    code = ex.ErrorCode ?? "VALIDATION_ERROR",
                    message = ex.Message,
                    operation = "relationship_create",
                    suggestions = ex.Suggestions
                }
            };
        }
        catch (InvalidOperationException ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Operation failed: {ex.Message}", ex, cancellationToken);

            return new
            {
                success = false,
                isError = true,
                error = new
                {
                    code = "OPERATION_FAILED",
                    message = ex.Message,
                    operation = "relationship_create",
                    suggestions = (string[]?)null
                }
            };
        }
        catch (ArgumentException ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Invalid argument: {ex.Message}", ex, cancellationToken);

            return new
            {
                success = false,
                isError = true,
                error = new
                {
                    code = "INVALID_ARGUMENT",
                    message = ex.Message,
                    operation = "relationship_create",
                    suggestions = (string[]?)null
                }
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to create relationship: {ex.Message}", ex, cancellationToken);

            return new
            {
                success = false,
                isError = true,
                error = new
                {
                    code = "TOM_ERROR",
                    message = ex.Message,
                    operation = "relationship_create",
                    suggestions = (string[]?)null
                }
            };
        }
    }

    private static string InferCardinality(Microsoft.AnalysisServices.Tabular.Column fromColumn, Microsoft.AnalysisServices.Tabular.Column toColumn)
    {
        var fromUnique = ReadBoolProperty(fromColumn, "IsUnique") || ReadBoolProperty(fromColumn, "IsKey");
        var toUnique = ReadBoolProperty(toColumn, "IsUnique") || ReadBoolProperty(toColumn, "IsKey");

        if (fromUnique && toUnique)
            return "OneToOne";
        if (fromUnique && !toUnique)
            return "OneToMany";
        if (!fromUnique && toUnique)
            return "ManyToOne";
        return "ManyToMany";
    }

    private static bool ReadBoolProperty(object target, string propertyName)
    {
        var property = target.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        if (property == null || property.PropertyType != typeof(bool))
            return false;

        var value = property.GetValue(target);
        return value is bool boolValue && boolValue;
    }
}

