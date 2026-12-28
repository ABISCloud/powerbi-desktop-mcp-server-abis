using System.Collections.ObjectModel;
using System.Text.Json;
using System.Linq;
using PbiMcpServer.Infrastructure.Resources;
using PbiMcpServer.Models.BestPractices;
using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Services.BestPractices;

public interface IMCodeContextAnalyzer
{
    Task<IReadOnlyList<MCodeIssue>> AnalyzeAsync(
        string tableName,
        string? mCode,
        TableTypeDetectionResult detection,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Applies context-aware rules to Power Query M code based on detected table type.
/// </summary>
public class MCodeContextAnalyzer : IMCodeContextAnalyzer
{
    private const string RulesResourceName = "PbiMcpServer.Config.powerquery-context-rules.json";
    private readonly SemaphoreSlim _loadGate = new(1, 1);
    private IReadOnlyList<MCodeContextRule>? _rules;

    public MCodeContextAnalyzer()
    {
    }

    public async Task<IReadOnlyList<MCodeIssue>> AnalyzeAsync(
        string tableName,
        string? mCode,
        TableTypeDetectionResult detection,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(detection);
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);

        var rules = await EnsureRulesAsync(cancellationToken).ConfigureAwait(false);
        var detectedType = detection.TableType;
        var result = new List<MCodeIssue>();

        if (detectedType == TableType.Unknown)
        {
            // If we cannot determine the table type, skip rule application to avoid noisy false positives.
            return result;
        }

        var codeLower = mCode?.ToLowerInvariant() ?? string.Empty;
        var detectedTypeName = detectedType.ToString();

        foreach (var rule in rules)
        {
            if (!RuleAppliesToType(rule, detectedTypeName))
            {
                continue;
            }

            if (rule.RequireContext && string.IsNullOrWhiteSpace(mCode))
            {
                continue;
            }

            var matchSatisfied = RuleMatchSatisfied(rule, codeLower);
            if (!matchSatisfied)
            {
                continue;
            }

            var requirementSatisfied = RuleRequirementSatisfied(rule, codeLower);
            if (requirementSatisfied)
            {
                // Emit informational recognition (non-blocking) when requirements are met.
                result.Add(new MCodeIssue
                {
                    Severity = rule.Severity,
                    Issue = $"{rule.Message} (rule: {rule.Id})"
                });
            }
            else
            {
                // Requirement not satisfied -> emit the issue
                result.Add(new MCodeIssue
                {
                    Severity = rule.Severity,
                    Issue = $"{rule.Message} (rule: {rule.Id})"
                });
            }
        }

        return result;
    }

    private async Task<IReadOnlyList<MCodeContextRule>> EnsureRulesAsync(CancellationToken cancellationToken)
    {
        if (_rules != null)
        {
            return _rules;
        }

        await _loadGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_rules != null)
            {
                return _rules;
            }

            var ruleSet = EmbeddedJson.DeserializeRequired<MCodeContextRuleSet>(
                RulesResourceName,
                new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip
                });

            if (ruleSet == null || ruleSet.Rules.Count == 0)
            {
                throw new InvalidOperationException($"Power Query context rules resource '{RulesResourceName}' is empty or invalid.");
            }

            _rules = new ReadOnlyCollection<MCodeContextRule>(ruleSet.Rules);
            return _rules;
        }
        finally
        {
            _loadGate.Release();
        }
    }

    private static bool RuleAppliesToType(MCodeContextRule rule, string detectedTypeName)
    {
        return rule.TableTypes.Any(t => string.Equals(t, detectedTypeName, StringComparison.OrdinalIgnoreCase));
    }

    private static bool RuleMatchSatisfied(MCodeContextRule rule, string codeLower)
    {
        if (rule.MatchAny == null || rule.MatchAny.Count == 0)
        {
            return true;
        }

        return rule.MatchAny.Any(p => codeLower.Contains(p, StringComparison.Ordinal));
    }

    private static bool RuleRequirementSatisfied(MCodeContextRule rule, string codeLower)
    {
        if (rule.MustContainAny == null || rule.MustContainAny.Count == 0)
        {
            return true;
        }

        return rule.MustContainAny.Any(p => codeLower.Contains(p, StringComparison.Ordinal));
    }

}
