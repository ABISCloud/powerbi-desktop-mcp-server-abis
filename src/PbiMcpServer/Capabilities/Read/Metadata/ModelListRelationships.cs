using System.Text.Json;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;

namespace PbiMcpServer.Capabilities.Read.Metadata;

/// <summary>
/// list_relationships tool - Returns all model relationships
/// </summary>
public class ModelListRelationships : IMcpCapability
{
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public ModelListRelationships(TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public string Name => "model.listRelationships";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        try
        {
            if (_logger != null)
                await _logger.LogInfoAsync("Listing all relationships from Power BI model...", cancellationToken);

            var metadata = _metadataProvider.GetModelMetadata();
            
            var relationships = metadata.Relationships
                .Select(rel => new
                {
                    name = rel.Name,
                    fromTable = rel.FromTable,
                    fromColumn = rel.FromColumn,
                    toTable = rel.ToTable,
                    toColumn = rel.ToColumn,
                    isActive = rel.IsActive,
                    crossFilterDirection = rel.CrossFilterDirection
                })
                .OrderBy(r => r.fromTable)
                .ThenBy(r => r.toTable)
                .ToList();

            var result = new
            {
                relationships = relationships,
                count = relationships.Count
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Found {relationships.Count} relationship(s)", cancellationToken);

            return result;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Failed to list relationships: {ex.Message}", ex, cancellationToken);
            throw new InvalidOperationException($"Failed to list relationships: {ex.Message}", ex);
        }
    }
}
































