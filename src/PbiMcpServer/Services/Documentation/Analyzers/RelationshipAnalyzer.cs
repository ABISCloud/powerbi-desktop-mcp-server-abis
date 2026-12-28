using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using Microsoft.Extensions.Logging;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Analyzes relationships in the model
/// </summary>
public class RelationshipAnalyzer : IRelationshipAnalyzer
{
    private readonly ILogger<RelationshipAnalyzer>? _logger;

    public RelationshipAnalyzer(ILogger<RelationshipAnalyzer>? logger = null)
    {
        _logger = logger;
    }

    public Task<List<Relationship>> AnalyzeRelationshipsAsync(
        Model model,
        CancellationToken cancellationToken = default)
    {
        var result = model.Relationships.Cast<Relationship>().ToList();
        return Task.FromResult(result);
    }

    public bool ValidateCardinality(Relationship relationship)
    {
        // TOM Relationship API doesn't directly expose cardinality
        // For now, return true (cardinality validation would require reflection or inference)
        // TODO: Implement cardinality validation using reflection or inference from table keys
        return true;
    }

    public bool DetectDataTypeMismatch(Relationship relationship)
    {
        try
        {
            // Cast to SingleColumnRelationship to access FromColumn/ToColumn
            var singleColumnRel = relationship as SingleColumnRelationship;
            if (singleColumnRel == null)
                return false;

            var fromColumn = singleColumnRel.FromColumn;
            var toColumn = singleColumnRel.ToColumn;

            if (fromColumn == null || toColumn == null)
                return false;

            // Check if data types are compatible
            var fromType = fromColumn.DataType;
            var toType = toColumn.DataType;

            // Exact match is always good
            if (fromType == toType)
                return false;

            // Some type combinations are compatible
            var compatibleTypes = new[]
            {
                (DataType.Int64, DataType.Double),
                (DataType.Double, DataType.Int64),
                (DataType.String, DataType.Variant),
                (DataType.Variant, DataType.String)
            };

            if (compatibleTypes.Any(t => (t.Item1 == fromType && t.Item2 == toType) ||
                                        (t.Item1 == toType && t.Item2 == fromType)))
            {
                return false;
            }

            // Mismatch detected
            return true;
        }
        catch
        {
            return false;
        }
    }
}
