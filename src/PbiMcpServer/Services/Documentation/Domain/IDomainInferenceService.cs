using System.Collections.Generic;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Services.Documentation.Domain;

/// <summary>
/// Interface for domain inference and business context analysis
/// </summary>
public interface IDomainInferenceService
{
    DomainDetectionResult DetectDomainWithConfidence(
        Model model,
        IReadOnlyList<DataSourceInfo>? sources = null,
        IDictionary<string, string>? columnDescriptions = null);

    string InferPrimaryDomain(Model model);
    List<string> DetectDomainPatterns(List<Table> tables);
    string InferBusinessContext(Model model);
}
