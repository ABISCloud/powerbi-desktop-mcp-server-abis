using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.Analysis;

public class ModelHealth : IMcpCapability
{
    private readonly IModelOperations _modelOperations;
    private readonly TomMetadataProvider _metadataProvider;
    private readonly FileLogger? _logger;

    public string Name => "model.health";

    public ModelHealth(IModelOperations modelOperations, TomMetadataProvider metadataProvider, FileLogger? logger = null)
    {
        _modelOperations = modelOperations;
        _metadataProvider = metadataProvider;
        _logger = logger;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _modelOperations.EnsureConnected();
        var metadata = _metadataProvider.GetModelMetadata(forceRefresh: true);

        var tableCount = metadata.Tables.Count;
        var columnCount = metadata.Tables.Sum(t => t.Columns.Count);
        var measureCount = metadata.Tables.Sum(t => t.Measures.Count);
        var relationshipCount = metadata.Relationships.Count;
        var hiddenColumns = metadata.Tables.Sum(t => t.Columns.Count(c => c.IsHidden));
        var missingDescriptions = metadata.Tables.Sum(t => t.Columns.Count(c => string.IsNullOrWhiteSpace(c.Description))) +
                                  metadata.Tables.Sum(t => t.Measures.Count(m => string.IsNullOrWhiteSpace(m.Description)));
        var inactiveRelationships = metadata.Relationships.Count(r => string.Equals(r.CrossFilterDirection, "None", StringComparison.OrdinalIgnoreCase));

        var score = 100;
        score -= Math.Min(20, missingDescriptions / 5);
        score -= Math.Min(10, hiddenColumns / 20);
        score -= Math.Min(20, inactiveRelationships * 2);
        score = Math.Max(0, score);

        var grade = score switch
        {
            >= 97 => "A+",
            >= 93 => "A",
            >= 90 => "A-",
            >= 85 => "B+",
            >= 80 => "B",
            >= 75 => "B-",
            >= 70 => "C+",
            >= 65 => "C",
            >= 60 => "C-",
            >= 50 => "D",
            _ => "F"
        };

        var recommendations = new List<string>();
        if (missingDescriptions > 0)
            recommendations.Add("Add descriptions to model objects with missing business context.");
        if (inactiveRelationships > 0)
            recommendations.Add("Review inactive relationships to reduce ambiguity and inactive joins.");
        if (measureCount == 0 && tableCount > 0)
            recommendations.Add("Add semantic measures for self-service reporting use cases.");

        object result = new
        {
            success = true,
            score,
            grade,
            storage = new
            {
                totalMB = 0d,
                largestTable = metadata.Tables.OrderByDescending(t => t.Columns.Count + t.Measures.Count).FirstOrDefault()?.Name,
                compressionRatio = (double?)null
            },
            relationships = new
            {
                total = relationshipCount,
                inactive = inactiveRelationships,
                active = relationshipCount - inactiveRelationships
            },
            objects = new
            {
                tables = tableCount,
                columns = columnCount,
                measures = measureCount
            },
            naming = new
            {
                violations = Array.Empty<string>()
            },
            recommendations
        };

        return Task.FromResult<object?>(result);
    }
}
