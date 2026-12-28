using System.Reflection;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Write.Relationship;

/// <summary>
/// relationship_update tool - Updates relationship properties
/// </summary>
public class ModelRelationshipUpdate : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly IPartitionService? _partitionService;
    private readonly FileLogger? _logger;

    // Note: SafetyLayer removed - simplified to direct execution
    public ModelRelationshipUpdate(
        IModelOperations modelOperations,
        IPartitionService? partitionService = null,
        FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _partitionService = partitionService;
        _logger = logger;
    }

    public string Name => "model.relationshipUpdate";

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

            if (!parameters.Value.TryGetProperty("properties", out var propertiesElement))
            {
                throw new ArgumentException("Properties object is required");
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"Updating relationship: {relationshipName}", cancellationToken);

            var model = _modelOperations.GetModel();

            // Find relationship by name (GUID) - search all relationship types
            var relationship = model.Relationships
                .FirstOrDefault(r => r.Name == relationshipName);

            if (relationship == null)
            {
                throw new InvalidOperationException($"Relationship '{relationshipName}' not found");
            }

            // Cast to SingleColumnRelationship to access properties
            var singleColumnRel = relationship as SingleColumnRelationship;
            if (singleColumnRel == null)
            {
                throw new InvalidOperationException($"Relationship '{relationshipName}' is not a single-column relationship and cannot be updated using this method");
            }

            var changes = new List<string>();

            // Direct execution - robustness kernel handles serialization and retries.
            // NOTE: an earlier version set properties named "Cardinality"/"CrossFilterDirection" via
            // reflection — those properties do not exist on TOM's SingleColumnRelationship (the real
            // ones are FromCardinality/ToCardinality and CrossFilteringBehavior), so both updates were
            // silently dropped and the tool reported "No valid properties to update" for otherwise
            // valid input. RelationshipPropertyMapper owns the correct mapping now.
            if (propertiesElement.TryGetProperty("cardinality", out var cardElement))
            {
                var cardStr = cardElement.GetString();
                if (!string.IsNullOrWhiteSpace(cardStr))
                {
                    if (RelationshipPropertyMapper.ApplyCardinality(singleColumnRel, cardStr))
                    {
                        changes.Add($"cardinality: {cardStr}");
                    }
                    else
                    {
                        changes.Add($"cardinality: already {cardStr} (no change)");
                    }
                }
            }

            if (propertiesElement.TryGetProperty("crossFilterDirection", out var filterElement))
            {
                var filterStr = filterElement.GetString();
                if (!string.IsNullOrWhiteSpace(filterStr))
                {
                    if (RelationshipPropertyMapper.ApplyCrossFilterDirection(singleColumnRel, filterStr))
                    {
                        changes.Add($"crossFilterDirection: {filterStr}");
                    }
                    else
                    {
                        changes.Add($"crossFilterDirection: already {filterStr} (no change)");
                    }
                }
            }

            // Update isActive if provided
            if (propertiesElement.TryGetProperty("isActive", out var activeElement))
            {
                var isActive = activeElement.GetBoolean();
                singleColumnRel.IsActive = isActive;
                changes.Add($"isActive: {isActive}");
            }

            if (changes.Count == 0)
            {
                throw new ArgumentException("No valid properties to update");
            }

            // Save changes
            await _modelOperations.SaveChangesAsync(cancellationToken);

            if (_logger != null)
                await _logger.LogInfoAsync($"Relationship '{relationshipName}' updated successfully. Changes: {string.Join(", ", changes)}", cancellationToken);

            // Cooldown period before refresh to allow Power BI Desktop to process changes
            await Task.Delay(TimeSpan.FromMilliseconds(1000), cancellationToken);

            // Refresh the model after relationship update since relationships affect multiple tables
            if (_partitionService != null)
            {
                if (_logger != null)
                    await _logger.LogInfoAsync($"Refreshing model after relationship update...", cancellationToken);

                try
                {
                    var refreshResult = await _partitionService.RefreshModelAsync(cancellationToken);
                    if (refreshResult.Success)
                    {
                        if (_logger != null)
                            await _logger.LogInfoAsync($"Model refreshed successfully after relationship update: {refreshResult.Message}", cancellationToken);
                    }
                    else
                    {
                        if (_logger != null)
                            await _logger.LogWarningAsync($"Model refresh completed with warnings after relationship update: {refreshResult.Message}", cancellationToken);
                    }
                }
                catch (Exception ex)
                {
                    // Log but don't fail the operation if refresh fails
                    if (_logger != null)
                        await _logger.LogWarningAsync($"Model refresh failed after relationship update: {ex.Message}. Relationship was updated successfully.", cancellationToken);
                }
            }

            return new
            {
                success = true,
                relationship = new
                {
                    name = singleColumnRel.Name,
                    fromTable = singleColumnRel.FromTable?.Name,
                    fromColumn = singleColumnRel.FromColumn?.Name,
                    toTable = singleColumnRel.ToTable?.Name,
                    toColumn = singleColumnRel.ToColumn?.Name,
                    cardinality = RelationshipPropertyMapper.DescribeCardinality(singleColumnRel),
                    crossFilterDirection = RelationshipPropertyMapper.DescribeCrossFilterDirection(singleColumnRel),
                    isActive = singleColumnRel.IsActive
                },
                changes = changes,
                message = $"Relationship '{relationshipName}' updated successfully"
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to update relationship: {ex.Message}", ex, cancellationToken);
            
            throw;
        }
    }

}

