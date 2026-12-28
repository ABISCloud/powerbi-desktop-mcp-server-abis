using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Analyzers;

/// <summary>
/// Interface for table analysis
/// </summary>
public interface ITableAnalyzer
{
    Task<List<TableAnalysis>> AnalyzeTablesAsync(
        Model model,
        CancellationToken cancellationToken = default);
    
    string DetermineTableDomain(Table table);
    string DetermineTableType(Table table);
    string DetermineStorageMode(Table table);
}
