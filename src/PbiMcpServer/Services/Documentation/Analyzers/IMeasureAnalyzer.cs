using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Interface for measure analysis and generation
/// </summary>
public interface IMeasureAnalyzer
{
    Task<List<MeasureCandidate>> GenerateMeasureCandidatesAsync(
        Model model,
        List<TableAnalysis> tables,
        CancellationToken cancellationToken = default);
    
    string CategorizeMeasure(Measure measure);
    int CalculateDaxComplexity(string expression);
    string ExtractDaxPattern(string expression);
}
