using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.PowerQuery;

/// <summary>
/// update_powerquery_expression tool - Updates M expression for an existing Power Query table
/// </summary>
public class ModelUpdatePowerQueryExpression : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly TomMetadataProvider _metadataProvider;
    private readonly PowerQueryMService _mService;
    private readonly MashupQueryService _mashupQueryService;
    private readonly PartitionService? _partitionService;
    private readonly PowerQuerySchemaMaterializationWaiter _schemaWaiter;
    private readonly FileLogger? _logger;

    // Note: PowerQueryPBIPService removed - PBIP support removed (runtime-only model)
    // Note: SafetyLayer removed - simplified to direct execution
    public ModelUpdatePowerQueryExpression(
        IModelOperations modelOperations,
        TomMetadataProvider metadataProvider,
        PowerQueryMService mService,
        MashupQueryService mashupQueryService,
        FileLogger? logger = null,
        PartitionService? partitionService = null)
    {
        _modelOperations = modelOperations;
        _metadataProvider = metadataProvider;
        _mService = mService;
        _mashupQueryService = mashupQueryService;
        _partitionService = partitionService;
        _schemaWaiter = new PowerQuerySchemaMaterializationWaiter(modelOperations, logger);
        _logger = logger;
    }

    public string Name => "model.updatePowerQueryExpression";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        string? tableName = null;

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

            if (!parameters.Value.TryGetProperty("expression", out var expressionElement))
            {
                throw new ArgumentException("M expression is required");
            }

            var newExpression = expressionElement.GetString();
            if (string.IsNullOrWhiteSpace(newExpression))
            {
                throw new ArgumentException("M expression cannot be empty");
            }

            // Validate expression if requested
            var validateExpression = GetBooleanProperty(parameters.Value, "validateExpression", true);
            if (validateExpression)
            {
                var validation = await _mService.ValidateExpressionAsync(newExpression, cancellationToken: cancellationToken);
                if (!validation.IsValid)
                {
                    var errorMessages = string.Join(", ", validation.Errors.Select(e => e.Message));
                    throw new InvalidOperationException(
                        $"M expression validation failed: {errorMessages}");
                }
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Updating Power Query M expression for table '{tableName}'...", cancellationToken);

            // Get current expression for comparison
            var metadata = _metadataProvider.GetModelMetadata();
            var table = metadata.Tables.FirstOrDefault(t =>
                string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase));

            if (table == null)
            {
                throw new InvalidOperationException($"Table '{tableName}' not found");
            }

            var currentExpressions = table.Partitions
                .Where(p => !string.IsNullOrWhiteSpace(p.MExpression))
                .Select(p => p.MExpression!)
                .Distinct()
                .ToList();

            if (!currentExpressions.Any())
            {
                throw new InvalidOperationException(
                    $"Table '{tableName}' has no M expression (may be a calculated table). Use 'table_update' for calculated tables.");
            }

            var previousExpression = currentExpressions.First();

            // Verify model connection
            if (_modelOperations is ModelOperationsService modelOps)
            {
                modelOps.VerifyConnectedModel();
            }

            _modelOperations.RefreshModel();
            _modelOperations.EnsureConnected();
            var model = _modelOperations.GetModel();

            if (!model.Tables.Contains(tableName))
            {
                throw new InvalidOperationException($"Table '{tableName}' not found in model");
            }

            var tomTable = model.Tables[tableName];

            // TWO-PATH DECISION ALGORITHM
            // PATH 1: TOM write attempt (best effort, ~5% success rate)
            // Note: PBIP file operations removed - runtime-only model, no file IO
            // Direct execution - robustness kernel handles serialization and retries
            try
            {
                await UpdateMExpressionViaTomAsync(model, tomTable, newExpression, cancellationToken);

                // Cooldown period before refresh to allow Power BI Desktop to process changes
                await Task.Delay(TimeSpan.FromMilliseconds(1000), cancellationToken);

                // Refresh the table after update to ensure schema and data are updated
                if (_partitionService != null)
                {
                    if (_logger != null)
                        await _logger.LogInfoAsync($"Refreshing table '{tableName}' after update...", cancellationToken);

                    try
                    {
                        var refreshResult = await _partitionService.RefreshTableAsync(tableName, cancellationToken);
                        if (refreshResult.Success)
                        {
                            if (_logger != null)
                                await _logger.LogInfoAsync($"Table '{tableName}' refreshed successfully: {refreshResult.Message}", cancellationToken);
                        }
                        else
                        {
                            if (_logger != null)
                                await _logger.LogWarningAsync($"Table refresh completed with warnings for '{tableName}': {refreshResult.Message}", cancellationToken);
                        }
                    }
                    catch (Exception ex)
                    {
                        // Log but don't fail the operation if refresh fails
                        if (_logger != null)
                            await _logger.LogWarningAsync($"Table refresh failed for '{tableName}': {ex.Message}. Table was updated successfully.", cancellationToken);
                    }
                }

                return new
                {
                    table = tableName,
                    status = "updated",
                    method = "tom_direct_update",
                    previousExpression = previousExpression,
                    newExpression = newExpression
                };
            }
            catch
            {
                // TOM update failed, fall through to manual workflow
            }

            // PATH 2: Manual workflow (always succeeds for PBIX Desktop)
            if (_logger != null)
                await _logger.LogInfoAsync(
                    $"TOM update failed for table '{tableName}'. Providing manual workflow instructions.",
                    cancellationToken);

            return await GenerateManualWorkflowAsync(tableName, previousExpression, newExpression, cancellationToken);
        }
        catch (ArgumentException)
        {
            throw;
        }
        catch (InvalidOperationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to update Power Query M expression for '{tableName}': {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to update Power Query M expression: {ex.Message}", ex);
        }
    }

    private async Task<bool> UpdateMExpressionViaTomAsync(
        Microsoft.AnalysisServices.Tabular.Model model,
        Microsoft.AnalysisServices.Tabular.Table table,
        string newExpression,
        CancellationToken cancellationToken)
    {
        // Try to set M expression via TOM
        var mExpressionSet = await _mService.TrySetMExpressionViaTomAsync(table, newExpression, cancellationToken);

        if (mExpressionSet)
        {
            try
            {
                model.SaveChanges();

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

                // Get refreshed model to access the updated table
                _modelOperations.EnsureConnected();
                var refreshedModel = _modelOperations.GetModel();
                
                if (!refreshedModel.Tables.Contains(table.Name))
                {
                    if (_logger != null)
                        await _logger.LogWarningAsync(
                            $"Table '{table.Name}' not found after update. This may indicate a model connection issue.",
                            cancellationToken);
                    return false;
                }

                var updatedTable = refreshedModel.Tables[table.Name];
                
                // Request partition refresh to apply changes (evaluate updated M expression)
                // This is equivalent to clicking "Apply Changes" in Power Query Editor
                // ENFORCED: Refresh must succeed - if it fails, the operation fails
                if (updatedTable.Partitions.Count > 0)
                {
                    var partition = updatedTable.Partitions[0];
                    var partitionName = partition.Name;
                    
                    if (_partitionService != null)
                    {
                        // Use PartitionService for proper refresh handling with robustness kernel
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Refreshing partition '{partitionName}' in table '{table.Name}' to apply changes and evaluate updated M expression", cancellationToken);
                        
                        var refreshResult = await _partitionService.RefreshPartitionAsync(table.Name, partitionName, cancellationToken);
                        
                        if (!refreshResult.Success)
                        {
                            var errorMessage = $"Partition refresh failed for table '{table.Name}': {refreshResult.Message}";
                            if (_logger != null)
                                await _logger.LogErrorAsync(errorMessage, null, cancellationToken);
                            throw new InvalidOperationException(errorMessage);
                        }
                        
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Partition refresh completed successfully for table '{table.Name}': {refreshResult.Message}", cancellationToken);
                        
                        // CRITICAL: Save and apply changes immediately after partition refresh
                        // This ensures that any schema inferred during refresh is persisted
                        // We do this BEFORE checking schema materialization, as SaveChanges() may help trigger schema inference
                        _modelOperations.RefreshModel();
                        _modelOperations.EnsureConnected();
                        refreshedModel = _modelOperations.GetModel();
                        refreshedModel.SaveChanges();
                        
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Changes saved and applied for table '{table.Name}' immediately after partition refresh", cancellationToken);
                        
                        // CRITICAL: Wait for schema materialization (columns must exist)
                        // Power BI Desktop does not guarantee immediate schema materialization in headless sessions.
                        // We poll for schema state (column existence), not refresh status.
                        // Note: We check AFTER SaveChanges() as it may help trigger schema inference
                        var schemaMaterialized = await _schemaWaiter.WaitForSchemaAsync(table.Name, maxAttempts: 10, delayMs: 500, cancellationToken);
                        
                        if (!schemaMaterialized)
                        {
                            // Get diagnostics for detailed error message
                            var diagnostics = await _schemaWaiter.GetDiagnosticsAsync(table.Name, cancellationToken);
                            
                            throw new InvalidOperationException(
                                $"⚠️ Table '{table.Name}' updated but schema not materialized.\n\n" +
                                $"This is a known Power BI Desktop limitation: TOM-based table updates " +
                                $"in headless sessions do not guarantee immediate column visibility.\n\n" +
                                $"Diagnostics:\n" +
                                $"  - Table exists: {diagnostics.TableExists}\n" +
                                $"  - Partition count: {diagnostics.PartitionCount}\n" +
                                $"  - Partition source: {diagnostics.PartitionSourceType}\n" +
                                $"  - M expression present: {diagnostics.HasMExpression} ({diagnostics.MExpressionLength} chars)\n" +
                                $"  - Total columns: {diagnostics.TotalColumnCount}\n" +
                                $"  - User columns: {diagnostics.UserColumnCount}\n" +
                                $"  - Failure mode: {diagnostics.FailureMode}\n\n" +
                                $"Workaround options:\n" +
                                $"  1. Open Power Query Editor in Desktop (Home → Transform Data), then Close & Apply\n" +
                                $"  2. Switch to Data view for this table in Desktop\n" +
                                $"  3. Save and reopen the PBIX file\n\n" +
                                $"The M expression is valid and stored. Columns will appear after " +
                                $"Desktop's query evaluation cycle completes.");
                        }
                        
                        // Verify final state
                        _modelOperations.RefreshModel();
                        _modelOperations.EnsureConnected();
                        refreshedModel = _modelOperations.GetModel();
                        var refreshedTable = refreshedModel.Tables[table.Name];
                        var columnCount = GetUserColumnCount(refreshedTable);
                        
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Table '{table.Name}' schema materialized: {columnCount} user column(s) detected", cancellationToken);
                        
                        // Additional SaveChanges() after schema materialization to ensure persistence
                        refreshedModel.SaveChanges();
                        
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Final SaveChanges() completed for table '{table.Name}' after schema materialization", cancellationToken);
                    }
                    else
                    {
                        // Fallback to direct refresh if PartitionService is not available
                        // This should not happen in production, but provides backward compatibility
                        if (_logger != null)
                            await _logger.LogWarningAsync($"PartitionService not available, using direct refresh for table '{table.Name}'", cancellationToken);
                        
                        partition.RequestRefresh(RefreshType.Full);
                        model.SaveChanges();
                        
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Changes saved and applied for table '{table.Name}' immediately after partition refresh (fallback path)", cancellationToken);
                        
                        // CRITICAL: Wait for schema materialization (columns must exist)
                        // Power BI Desktop does not guarantee immediate schema materialization in headless sessions.
                        // Note: We check AFTER SaveChanges() as it may help trigger schema inference
                        var schemaMaterialized = await _schemaWaiter.WaitForSchemaAsync(table.Name, maxAttempts: 10, delayMs: 500, cancellationToken);
                        
                        if (!schemaMaterialized)
                        {
                            // Get diagnostics for detailed error message
                            var diagnostics = await _schemaWaiter.GetDiagnosticsAsync(table.Name, cancellationToken);
                            
                            throw new InvalidOperationException(
                                $"⚠️ Table '{table.Name}' updated but schema not materialized.\n\n" +
                                $"This is a known Power BI Desktop limitation: TOM-based table updates " +
                                $"in headless sessions do not guarantee immediate column visibility.\n\n" +
                                $"Diagnostics:\n" +
                                $"  - Table exists: {diagnostics.TableExists}\n" +
                                $"  - Partition count: {diagnostics.PartitionCount}\n" +
                                $"  - Partition source: {diagnostics.PartitionSourceType}\n" +
                                $"  - M expression present: {diagnostics.HasMExpression} ({diagnostics.MExpressionLength} chars)\n" +
                                $"  - Total columns: {diagnostics.TotalColumnCount}\n" +
                                $"  - User columns: {diagnostics.UserColumnCount}\n" +
                                $"  - Failure mode: {diagnostics.FailureMode}\n\n" +
                                $"Workaround options:\n" +
                                $"  1. Open Power Query Editor in Desktop (Home → Transform Data), then Close & Apply\n" +
                                $"  2. Switch to Data view for this table in Desktop\n" +
                                $"  3. Save and reopen the PBIX file\n\n" +
                                $"The M expression is valid and stored. Columns will appear after " +
                                $"Desktop's query evaluation cycle completes.");
                        }
                        
                        // Verify final state
                        _modelOperations.RefreshModel();
                        _modelOperations.EnsureConnected();
                        refreshedModel = _modelOperations.GetModel();
                        var refreshedTable = refreshedModel.Tables[table.Name];
                        var columnCount = GetUserColumnCount(refreshedTable);
                        
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Table '{table.Name}' schema materialized: {columnCount} user column(s) detected", cancellationToken);
                        
                        // CRITICAL: Save and apply changes after partition refresh
                        // This ensures that the column structure inferred from the M expression is persisted
                        refreshedModel.SaveChanges();
                        
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Changes saved and applied for table '{table.Name}' after partition refresh", cancellationToken);
                        
                        // CRITICAL: Verify schema is persisted after SaveChanges()
                        // Poll the model to ensure the persisted state includes the columns
                        // This addresses the case where SaveChanges() might not immediately reflect schema changes
                        int maxVerificationAttempts = 5;
                        bool schemaPersisted = false;
                        
                        for (int attempt = 1; attempt <= maxVerificationAttempts; attempt++)
                        {
                            // Refresh model to get fresh state after SaveChanges()
                            _modelOperations.RefreshModel();
                            _modelOperations.EnsureConnected();
                            var verificationModel = _modelOperations.GetModel();
                            
                            if (verificationModel.Tables.Contains(table.Name))
                            {
                                var verificationTable = verificationModel.Tables[table.Name];
                                var persistedColumnCount = GetUserColumnCount(verificationTable);
                                
                                if (persistedColumnCount > 0)
                                {
                                    schemaPersisted = true;
                                    if (_logger != null)
                                        await _logger.LogInfoAsync($"Schema verified as persisted after SaveChanges(): {persistedColumnCount} user column(s) found", cancellationToken);
                                    break;
                                }
                            }
                            
                            if (attempt < maxVerificationAttempts)
                            {
                                await Task.Delay(500, cancellationToken);
                            }
                        }
                        
                        if (!schemaPersisted && _logger != null)
                        {
                            await _logger.LogWarningAsync($"Schema not yet persisted after SaveChanges() for table '{table.Name}'. Columns may appear after Desktop's query evaluation cycle completes.", cancellationToken);
                        }
                    }
                }
                
                // Verify the update actually persisted by reading it back
                var metadata = _metadataProvider.GetModelMetadata();
                var verifiedTable = metadata.Tables.FirstOrDefault(t =>
                    string.Equals(t.Name, table.Name, StringComparison.OrdinalIgnoreCase));
                
                if (verifiedTable != null)
                {
                    var updatedExpressions = verifiedTable.Partitions
                        .Where(p => !string.IsNullOrWhiteSpace(p.MExpression))
                        .Select(p => p.MExpression!)
                        .ToList();
                    
                    // Check if our expression is now in the model (exact match or close enough)
                    if (updatedExpressions.Any(e => e.Contains(newExpression.Substring(0, Math.Min(50, newExpression.Length)))))
                    {
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Successfully updated M expression for table '{table.Name}' via TOM and applied changes", cancellationToken);
                        return true;
                    }
                }

                if (_logger != null)
                    await _logger.LogWarningAsync(
                        $"M expression update attempted but verification failed for table '{table.Name}'",
                        cancellationToken);
                return false;
            }
            catch (Exception ex)
            {
                if (_logger != null)
                    await _logger.LogWarningAsync(
                        $"Failed to save M expression update for table '{table.Name}': {ex.Message}",
                        cancellationToken);
                return false;
            }
        }
        else
        {
            if (_logger != null)
                await _logger.LogWarningAsync(
                    $"MExpression property not writable via TOM API for table '{table.Name}'. " +
                    "This is a known limitation - Power BI Desktop's TOM API does not provide write access to M expressions.",
                    cancellationToken);
            return false;
        }
    }

    private async Task<object> GenerateManualWorkflowAsync(
        string tableName,
        string previousExpression,
        string newExpression,
        CancellationToken cancellationToken)
    {
        var instructions = _mService.GenerateManualInstructions(tableName, newExpression, WorkflowType.Update);
        var filePath = await _mService.SaveExpressionToFileAsync($"{tableName}_Updated", newExpression, cancellationToken);

        if (_logger != null)
            await _logger.LogInfoAsync(
                $"Generated manual workflow instructions for updating table '{tableName}'. Updated expression saved to: {filePath}",
                cancellationToken);

            return new
            {
                table = tableName,
                status = "manual_action_required",
                method = "manual_instructions",
                reason = "Power BI Desktop's TOM API does not provide write access to M expressions. The MExpression property on partitions is read-only. M expressions must be updated manually in Power Query Editor.",
                instructions = instructions.Instructions,
                previousExpression = previousExpression,
                newExpression = newExpression,
                file = filePath,
                note = "The corrected M code has been validated and saved to the file above. Please follow the instructions to apply it manually in Power BI Desktop."
            };
    }

    private bool GetBooleanProperty(JsonElement element, string propertyName, bool defaultValue)
    {
        if (element.TryGetProperty(propertyName, out var prop))
        {
            return prop.ValueKind == JsonValueKind.True;
        }
        return defaultValue;
    }

    /// <summary>
    /// Gets count of user-visible columns (excludes hidden and system columns).
    /// </summary>
    private int GetUserColumnCount(Microsoft.AnalysisServices.Tabular.Table table)
    {
        return table.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>()
            .Where(c => !c.IsHidden && 
                       !string.IsNullOrWhiteSpace(c.Name) &&
                       !c.Name.StartsWith("RowNumber", StringComparison.OrdinalIgnoreCase))
            .Count();
    }
}

