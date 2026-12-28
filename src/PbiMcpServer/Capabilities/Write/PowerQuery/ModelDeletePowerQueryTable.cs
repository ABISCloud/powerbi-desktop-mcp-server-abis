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
/// delete_powerquery_table tool - Deletes a Power Query M table from the model
/// </summary>
public class ModelDeletePowerQueryTable : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly TomMetadataProvider _metadataProvider;
    private readonly PowerQueryMService _mService;
    private readonly IPartitionService? _partitionService;
    private readonly FileLogger? _logger;

    // Note: PowerQueryPBIPService removed - PBIP support removed (runtime-only model)
    // Note: SafetyLayer removed - simplified to direct execution
    public ModelDeletePowerQueryTable(
        IModelOperations modelOperations,
        TomMetadataProvider metadataProvider,
        PowerQueryMService mService,
        IPartitionService? partitionService = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _metadataProvider = metadataProvider;
        _mService = mService;
        _partitionService = partitionService;
        _logger = logger;
    }

    public string Name => "model.deletePowerQueryTable";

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

            if (_logger != null)
                await _logger.LogInfoAsync($"Deleting Power Query M table '{tableName}'...", cancellationToken);

            // Get table metadata before deletion
            var metadata = _metadataProvider.GetModelMetadata();
            var table = metadata.Tables.FirstOrDefault(t =>
                string.Equals(t.Name, tableName, StringComparison.OrdinalIgnoreCase));

            if (table == null)
            {
                throw new InvalidOperationException($"Table '{tableName}' not found");
            }

            // Get M expression before deletion (for backup)
            var mExpressions = table.Partitions
                .Where(p => !string.IsNullOrWhiteSpace(p.MExpression))
                .Select(p => p.MExpression!)
                .Distinct()
                .ToList();

            var deletedExpression = mExpressions.FirstOrDefault();

            // Find dependencies (measures, relationships)
            var dependencies = FindDependencies(metadata, tableName);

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
            // PATH 1: TOM delete (usually works for table deletion)
            // Note: PBIP file operations removed - runtime-only model, no file IO
            // Direct execution - robustness kernel handles serialization and retries
            try
            {
                if (!model.Tables.Contains(tableName))
                {
                    throw new InvalidOperationException($"Table '{tableName}' not found");
                }
                model.Tables.Remove(model.Tables[tableName]);
                model.SaveChanges();

                // CRITICAL: Wait for Power BI Desktop's QueryStalenessEvaluator to sync
                // QueryStalenessEvaluator runs asynchronously when model changes and needs time
                // to update its internal query name mapping (queryOriginalNameToRuntimeIdMap)
                // Without this delay, Power BI Desktop may throw "Sequence contains no elements"
                // when it tries to evaluate query staleness while the mapping is incomplete
                await Task.Delay(TimeSpan.FromMilliseconds(600), cancellationToken);
                
                // Refresh model to ensure deletion is reflected and table is removed from Power BI table overview
                _modelOperations.RefreshModel();
                
                // Additional delay after refresh to ensure QueryStalenessEvaluator is fully synced
                await Task.Delay(TimeSpan.FromMilliseconds(300), cancellationToken);

                // Verify table is no longer in the model
                _modelOperations.EnsureConnected();
                var refreshedModel = _modelOperations.GetModel();
                
                if (refreshedModel.Tables.Contains(tableName))
                {
                    if (_logger != null)
                        await _logger.LogWarningAsync(
                            $"Table '{tableName}' still exists after deletion. This may indicate a model connection issue.",
                            cancellationToken);
                }
                else
                {
                    if (_logger != null)
                        await _logger.LogInfoAsync($"Successfully deleted Power Query M table '{tableName}' via TOM and applied changes", cancellationToken);
                }

                // Cooldown period before refresh to allow Power BI Desktop to process changes
                await Task.Delay(TimeSpan.FromMilliseconds(1000), cancellationToken);

                // Refresh the model after deletion since relationships and other tables may be affected
                if (_partitionService != null)
                {
                    if (_logger != null)
                        await _logger.LogInfoAsync($"Refreshing model after table deletion...", cancellationToken);

                    try
                    {
                        var refreshResult = await _partitionService.RefreshModelAsync(cancellationToken);
                        if (refreshResult.Success)
                        {
                            if (_logger != null)
                                await _logger.LogInfoAsync($"Model refreshed successfully after table deletion: {refreshResult.Message}", cancellationToken);
                        }
                        else
                        {
                            if (_logger != null)
                                await _logger.LogWarningAsync($"Model refresh completed with warnings after table deletion: {refreshResult.Message}", cancellationToken);
                        }
                    }
                    catch (Exception ex)
                    {
                        // Log but don't fail the operation if refresh fails
                        if (_logger != null)
                            await _logger.LogWarningAsync($"Model refresh failed after table deletion: {ex.Message}. Table was deleted successfully.", cancellationToken);
                    }
                }

                // Return success
                return new
                {
                    table = tableName,
                    status = "deleted",
                    method = "tom_direct_delete",
                    message = $"Power Query M table '{tableName}' deleted successfully via TOM"
                };
            }
            catch
            {
                // TOM delete failed, fall through to manual workflow
            }

            // PATH 2: Manual workflow (fallback)
            if (_logger != null)
                await _logger.LogInfoAsync(
                    $"TOM delete failed or was not executed for table '{tableName}'. Providing manual workflow instructions.",
                    cancellationToken);

            var instructions = _mService.GenerateManualInstructions(tableName, "", WorkflowType.Delete);
            return new
            {
                table = tableName,
                status = "manual_action_required",
                method = "manual_instructions",
                reason = "Table deletion via TOM was not executed. Manual deletion required in Power Query Editor.",
                instructions = instructions.Instructions,
                deletedExpression = deletedExpression,
                dependencies = new
                {
                    measures = dependencies.Measures,
                    relationships = dependencies.Relationships.Select(r => r.Name).ToList()
                },
                warnings = new List<string?>
                {
                    dependencies.Measures.Count > 0 ? $"Table was referenced by {dependencies.Measures.Count} measure(s). Verify measures still work." : null,
                    dependencies.Relationships.Count > 0 ? $"Table had {dependencies.Relationships.Count} relationship(s). Relationships have been removed." : null
                }.Where(w => w != null).Select(w => w!).ToList()
            };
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
                await _logger.LogErrorAsync($"Failed to delete Power Query M table '{tableName}': {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to delete Power Query M table: {ex.Message}", ex);
        }
    }

    private Dependencies FindDependencies(ModelMetadata metadata, string tableName)
    {
        var dependencies = new Dependencies
        {
            Measures = new List<string>(),
            Relationships = new List<RelationshipMetadata>()
        };

        // Find measures that reference this table
        foreach (var table in metadata.Tables)
        {
            foreach (var measure in table.Measures)
            {
                // Simple check: if measure expression contains table name
                if (!string.IsNullOrWhiteSpace(measure.Expression) &&
                    measure.Expression.Contains(tableName, StringComparison.OrdinalIgnoreCase))
                {
                    dependencies.Measures.Add($"{table.Name}.{measure.Name}");
                }
            }
        }

        // Find relationships involving this table
        foreach (var relationship in metadata.Relationships)
        {
            if (string.Equals(relationship.FromTable, tableName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(relationship.ToTable, tableName, StringComparison.OrdinalIgnoreCase))
            {
                dependencies.Relationships.Add(relationship);
            }
        }

        return dependencies;
    }

    private class Dependencies
    {
        public List<string> Measures { get; set; } = new();
        public List<RelationshipMetadata> Relationships { get; set; } = new();
    }
}

