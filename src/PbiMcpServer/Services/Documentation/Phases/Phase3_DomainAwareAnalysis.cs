using System.Collections.Generic;
using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Phases;
using PbiMcpServer.Contracts;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Services.AI;
using System.Text.Json;
using System.IO;

namespace PbiMcpServer.Services.Documentation.Phases;

/// <summary>
/// Phase 3: Domain-Aware Analysis
/// Infers domain patterns and business context.
/// Extracts data sources from M-code early so domain detection has all signals.
/// </summary>
public class Phase3_DomainAwareAnalysis : IAnalysisPhase
{
    private readonly IDomainInferenceService _domainService;
    private readonly PowerQuerySourceScanner _powerQuerySourceScanner;
    private readonly IClaudeSamplingService _ai;
    private readonly ILogger<Phase3_DomainAwareAnalysis>? _logger;

    public string PhaseName => "Data Flow & Transformation Truth";
    public int PhaseNumber => 3;

    public Phase3_DomainAwareAnalysis(
        IDomainInferenceService domainService,
        PowerQuerySourceScanner powerQuerySourceScanner,
        IClaudeSamplingService ai,
        ILogger<Phase3_DomainAwareAnalysis>? logger = null)
    {
        _domainService = domainService;
        _powerQuerySourceScanner = powerQuerySourceScanner ?? throw new ArgumentNullException(nameof(powerQuerySourceScanner));
        _ai = ai;
        _logger = logger;
    }

    public async Task<PhaseResult> ExecuteAsync(
        AnalysisContext context,
        CancellationToken cancellationToken = default)
    {
        var result = new PhaseResult
        {
            PhaseName = PhaseName,
            PhaseNumber = PhaseNumber
        };

        try
        {
            _logger?.LogInformation("Phase 3: Domain-Aware Analysis started");

            // #region agent log
            // #endregion

            // PHASE 1 REFACTOR: AI sampling removed - pure data extraction only
            // Domain inference now uses rule-based detection only

            // Extract data sources directly from model partitions (don't wait for Phase 8)
            var dataSources = ExtractDataSourcesFromModel(context.Model);
            context.SetData("dataSources", dataSources);
            _logger?.LogInformation("Phase 3: Extracted {Count} data sources from model", dataSources.Count);

            // Detect domain using all signals (rule-based only)
            var domainDetection = _domainService.DetectDomainWithConfidence(context.Model, dataSources);
            var primaryDomain = _domainService.InferPrimaryDomain(context.Model);

            _logger?.LogInformation("Phase 3: Domain detected = {Domain} ({Confidence:P0})", primaryDomain, domainDetection.Confidence);

            // Detect domain patterns
            var tables = context.Model.Tables.Cast<Table>().ToList();
            var patterns = _domainService.DetectDomainPatterns(tables);
            
            // Infer business context
            var businessContext = _domainService.InferBusinessContext(context.Model);

            // Store in context for later phases
            context.SetData("domainDetection", domainDetection);
            context.SetData("primaryDomain", primaryDomain);
            context.SetData("domainPatterns", patterns);
            context.SetData("businessContext", businessContext);

            _logger?.LogInformation("Phase 3 complete: Domain={Domain}, Confidence={Confidence:P0}, Patterns={PatternCount}",
                primaryDomain, domainDetection.Confidence, patterns.Count);

            // #region agent log
            // #endregion

            result.Success = true;
            result.Data = new
            {
                PrimaryDomain = primaryDomain,
                Confidence = domainDetection.Confidence,
                Patterns = patterns,
                DataSourceCount = dataSources.Count
            };
        }
        catch (Exception ex)
        {
            // #region agent log
            // #endregion
            _logger?.LogError(ex, "Phase 3 failed");
            result.Success = false;
            result.Errors.Add(ex.Message);
        }

        return await Task.FromResult(result);
    }

    /// <summary>
    /// Extract data sources directly from model partition M-expressions.
    /// </summary>
    private IReadOnlyList<DataSourceInfo> ExtractDataSourcesFromModel(Model model)
    {
        var mCodeList = new List<(string TableName, string MCode)>();

        foreach (var table in model.Tables.Cast<Table>())
        {
            foreach (var partition in table.Partitions.Cast<Microsoft.AnalysisServices.Tabular.Partition>())
            {
                if (partition.Source is MPartitionSource mSource && !string.IsNullOrWhiteSpace(mSource.Expression))
                {
                    mCodeList.Add((table.Name, mSource.Expression));
                }
            }
        }

        if (mCodeList.Count == 0)
            return Array.Empty<DataSourceInfo>();

        // Build minimal ModelMetadata to feed PowerQuerySourceScanner
        var metadata = new ModelMetadata
        {
            Name = model.Name ?? "Model",
            Tables = mCodeList.Select(m => new TableMetadata
            {
                Name = m.TableName,
                Partitions = new List<PartitionMetadata>
                {
                    new() { Name = m.TableName, MExpression = m.MCode }
                }
            }).ToList()
        };

        return _powerQuerySourceScanner.Extract(metadata);
    }
}
