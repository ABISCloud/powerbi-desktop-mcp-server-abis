using System.Linq;
using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Analysis;

/// <summary>
/// Evaluates the connected Power BI model against Microsoft Best Practice Analyzer (BPA) rules
/// sourced from https://github.com/microsoft/Analysis-Services/blob/master/BestPracticeRules/BPARules.json.
///
/// Returns a numeric quality score (0–100), a letter grade, and a categorized list of violations
/// with severity, affected object names, and remediation guidance.
/// </summary>
public sealed class ModelAnalyzeBestPractices : IMcpCapability
{
    private readonly TomConnectionManager _connectionManager;
    private readonly IDaxBpaRulesService _rulesService;
    private readonly DaxBpaRuleEvaluator _evaluator;
    private readonly IBpaSuggestionEnrichmentService? _enrichmentService;
    private readonly FileLogger? _logger;

    public string Name => "model.analyzeBestPractices";

    public ModelAnalyzeBestPractices(
        TomConnectionManager connectionManager,
        IDaxBpaRulesService rulesService,
        DaxBpaRuleEvaluator evaluator,
        IBpaSuggestionEnrichmentService? enrichmentService = null,
        FileLogger? logger = null)
    {
        _connectionManager = connectionManager ?? throw new ArgumentNullException(nameof(connectionManager));
        _rulesService = rulesService ?? throw new ArgumentNullException(nameof(rulesService));
        _evaluator = evaluator ?? throw new ArgumentNullException(nameof(evaluator));
        _enrichmentService = enrichmentService;
        _logger = logger;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var severityFilter = ReadString(parameters, "min_severity");
        var categoryFilter = ReadString(parameters, "category");
        var outputFormat = ReadString(parameters, "output_format") ?? "summary";
        var persistSuggestions = ReadBool(parameters, "persist_suggestions") ?? false;

        var server = _connectionManager.GetServer();
        var db = server.Databases.Cast<Database>().FirstOrDefault()
            ?? throw new InvalidOperationException("No connected model found. Run connect_model first.");

        var allRules = await _rulesService.GetRulesAsync(cancellationToken).ConfigureAwait(false);
        var result = await _evaluator.EvaluateAsync(db, allRules, cancellationToken).ConfigureAwait(false);

        if (_logger != null)
            await _logger.LogInfoAsync(
                $"[analyze_best_practices] Model '{db.Name}' scored {result.QualityScore}/100 ({result.Grade}), " +
                $"{result.TotalViolations} violations across {result.RulesEvaluated} rules evaluated.",
                cancellationToken).ConfigureAwait(false);

        // Apply optional filters
        var violations = result.Violations.AsEnumerable();

        if (int.TryParse(severityFilter, out var minSev) && minSev > 0)
            violations = violations.Where(v => v.Severity >= minSev);

        if (!string.IsNullOrWhiteSpace(categoryFilter))
            violations = violations.Where(v =>
                v.Category.Contains(categoryFilter, StringComparison.OrdinalIgnoreCase));

        var filteredViolations = violations.ToList();
        object? suggestions = null;

        if (persistSuggestions)
        {
            if (_enrichmentService == null)
            {
                suggestions = new
                {
                    suggestions_persisted = false,
                    reason = "ABIS workspace bridge is unavailable in current runtime."
                };
            }
            else
            {
                var enrichment = await _enrichmentService.EnrichAsync(
                    new Models.BestPractices.BpaEvaluationResult
                    {
                        QualityScore = result.QualityScore,
                        Grade = result.Grade,
                        TotalViolations = result.TotalViolations,
                        RulesEvaluated = result.RulesEvaluated,
                        RulesSkipped = result.RulesSkipped,
                        Violations = filteredViolations
                    },
                    cancellationToken).ConfigureAwait(false);

                suggestions = new
                {
                    suggestions_persisted = enrichment.Success,
                    enriched = enrichment.EnrichedCount,
                    skipped = enrichment.SkippedCount,
                    workspace_id = enrichment.WorkspaceId,
                    graph_id = enrichment.GraphId,
                    error = enrichment.Error
                };
            }
        }

        if (outputFormat == "detailed")
        {
            var detailedResponse = new
            {
                success = true,
                modelName = db.Name,
                qualityScore = result.QualityScore,
                grade = result.Grade,
                rulesEvaluated = result.RulesEvaluated,
                totalViolations = result.TotalViolations,
                filteredViolations = filteredViolations.Count,
                skippedRules = new
                {
                    count = result.RulesSkipped,
                    reason = "These rules require VertiPaq annotation data (run VertiPaq Analyzer first)",
                    ruleIds = result.SkippedRuleIds
                },
                bpaRulesSource = "https://github.com/microsoft/Analysis-Services/blob/master/BestPracticeRules/BPARules.json",
                violations = filteredViolations.Select(v => new
                {
                    ruleId = v.RuleId,
                    ruleName = v.RuleName,
                    category = v.Category,
                    severity = v.Severity,
                    severityLabel = SeverityLabel(v.Severity),
                    objectType = v.ObjectType,
                    objectName = v.ObjectName,
                    description = v.Description
                })
            };

            if (suggestions != null)
            {
                return new
                {
                    detailedResponse.success,
                    detailedResponse.modelName,
                    detailedResponse.qualityScore,
                    detailedResponse.grade,
                    detailedResponse.rulesEvaluated,
                    detailedResponse.totalViolations,
                    detailedResponse.filteredViolations,
                    detailedResponse.skippedRules,
                    detailedResponse.bpaRulesSource,
                    detailedResponse.violations,
                    suggestions
                };
            }
            return detailedResponse;
        }

        // Default: summary with violations grouped by category
        var categorySummary = filteredViolations
            .GroupBy(v => v.Category)
            .OrderByDescending(g => g.Max(v => v.Severity))
            .Select(g => new
            {
                category = g.Key,
                count = g.Count(),
                maxSeverity = g.Max(v => v.Severity),
                violations = g.OrderByDescending(v => v.Severity).Select(v => new
                {
                    ruleId = v.RuleId,
                    ruleName = v.RuleName,
                    severity = v.Severity,
                    severityLabel = SeverityLabel(v.Severity),
                    objectName = v.ObjectName
                })
            });

        var summaryResponse = new
        {
            success = true,
            modelName = db.Name,
            qualityScore = result.QualityScore,
            grade = result.Grade,
            rulesEvaluated = result.RulesEvaluated,
            totalViolations = result.TotalViolations,
            filteredViolations = filteredViolations.Count,
            skippedRules = new
            {
                count = result.RulesSkipped,
                reason = "These rules require VertiPaq annotation data (run VertiPaq Analyzer first)",
                ruleIds = result.SkippedRuleIds
            },
            bpaRulesSource = "https://github.com/microsoft/Analysis-Services/blob/master/BestPracticeRules/BPARules.json",
            categorySummary
        };

        if (suggestions != null)
        {
            return new
            {
                summaryResponse.success,
                summaryResponse.modelName,
                summaryResponse.qualityScore,
                summaryResponse.grade,
                summaryResponse.rulesEvaluated,
                summaryResponse.totalViolations,
                summaryResponse.filteredViolations,
                summaryResponse.skippedRules,
                summaryResponse.bpaRulesSource,
                summaryResponse.categorySummary,
                suggestions
            };
        }
        return summaryResponse;
    }

    private static string SeverityLabel(int severity) => severity switch
    {
        1 => "Low",
        2 => "Minor",
        3 => "Important",
        4 => "Critical",
        5 => "Blocker",
        _ => "Unknown"
    };

    private static string? ReadString(JsonElement? parameters, string key)
    {
        if (!parameters.HasValue || parameters.Value.ValueKind != JsonValueKind.Object)
            return null;
        if (!parameters.Value.TryGetProperty(key, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;
        return prop.GetString();
    }

    private static bool? ReadBool(JsonElement? parameters, string key)
    {
        if (!parameters.HasValue || parameters.Value.ValueKind != JsonValueKind.Object)
            return null;
        if (!parameters.Value.TryGetProperty(key, out var prop))
            return null;

        return prop.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when bool.TryParse(prop.GetString(), out var parsed) => parsed,
            _ => null
        };
    }
}
