using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Interface for relationship analysis
/// </summary>
public interface IRelationshipAnalyzer
{
    Task<List<Relationship>> AnalyzeRelationshipsAsync(
        Model model,
        CancellationToken cancellationToken = default);
    
    bool ValidateCardinality(Relationship relationship);
    bool DetectDataTypeMismatch(Relationship relationship);
}
