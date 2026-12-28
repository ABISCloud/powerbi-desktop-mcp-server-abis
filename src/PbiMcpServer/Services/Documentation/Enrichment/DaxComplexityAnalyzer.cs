using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Services.Documentation.Enrichment;

public sealed class DaxComplexityAnalyzer
{
    private readonly IReadOnlyList<CompiledDaxPattern> _patterns;
    private readonly AutodocEnrichmentConfig _config;

    public DaxComplexityAnalyzer(AutodocEnrichmentConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _config.ValidateOrThrow();

        _patterns = _config.Scoring.DaxPatternWeights
            .Select(p => new CompiledDaxPattern(
                PatternId: p.PatternId,
                Regex: new Regex(p.Regex, RegexOptions.IgnoreCase | RegexOptions.Compiled),
                Weight: p.Weight,
                Rationale: p.Rationale))
            .ToList();
    }

    public DaxComplexityAnalysisResult Analyze(IReadOnlyList<Measure>? measures)
    {
        if (measures == null)
        {
            return new DaxComplexityAnalysisResult
            {
                Availability = AnalysisAvailability.NotAvailable("Measures were not provided to DAX complexity analyzer."),
                TotalMeasures = 0,
                MeasuresAnalyzed = 0
            };
        }

        var totalMeasures = measures.Count;

        var eligibleMeasures = measures
            .Where(m => !string.IsNullOrWhiteSpace(m.Expression))
            .ToList();

        if (eligibleMeasures.Count == 0)
        {
            return new DaxComplexityAnalysisResult
            {
                Availability = AnalysisAvailability.NotAvailable("No measures with DAX expressions were available for analysis."),
                TotalMeasures = totalMeasures,
                MeasuresAnalyzed = 0
            };
        }

        var max = _config.Budgets.MaxMeasuresForDaxComplexity;
        if (eligibleMeasures.Count > max && _config.Budgets.DaxComplexityOverflowPolicy == BudgetOverflowPolicy.Skip)
        {
            return new DaxComplexityAnalysisResult
            {
                Availability = AnalysisAvailability.Skipped($"DAX complexity analysis skipped by budget. Measures with expressions: {eligibleMeasures.Count}. Budget maxMeasuresForDaxComplexity: {max}."),
                TotalMeasures = totalMeasures,
                MeasuresAnalyzed = 0
            };
        }

        var analyzed = eligibleMeasures;
        string? notes = null;
        if (eligibleMeasures.Count > max && _config.Budgets.DaxComplexityOverflowPolicy == BudgetOverflowPolicy.SampleFirstN)
        {
            analyzed = eligibleMeasures.Take(max).ToList();
            notes = $"Sampled first {max} measures due to budget (measures with expressions: {eligibleMeasures.Count}).";
        }

        var perMeasure = new List<DaxMeasureComplexity>(analyzed.Count);
        var patternCounts = _patterns.ToDictionary(p => p.PatternId, _ => 0, StringComparer.OrdinalIgnoreCase);

        foreach (var measure in analyzed)
        {
            var expression = measure.Expression ?? string.Empty;

            var detected = new List<string>();
            var score = 0;

            foreach (var p in _patterns)
            {
                if (p.Regex.IsMatch(expression))
                {
                    score += p.Weight;
                    detected.Add(p.PatternId);
                    patternCounts[p.PatternId]++;
                }
            }

            var level = ScoreToLevel(score);

            perMeasure.Add(new DaxMeasureComplexity
            {
                MeasureName = measure.Name,
                TableName = measure.Table?.Name ?? "(unknown)",
                Score = score,
                Level = level,
                PatternsDetected = detected,
                Recommendation = level == "High"
                    ? "Refactor likely beneficial; performance gain not measured."
                    : null
            });
        }

        var distribution = new DaxComplexityDistribution
        {
            Low = perMeasure.Count(m => m.Level == "Low"),
            Medium = perMeasure.Count(m => m.Level == "Medium"),
            High = perMeasure.Count(m => m.Level == "High")
        };

        var patternSummaries = _patterns
            .Select(p => new DaxPatternSummary
            {
                PatternId = p.PatternId,
                Count = patternCounts[p.PatternId],
                Weight = p.Weight,
                Rationale = p.Rationale
            })
            .Where(s => s.Count > 0)
            .OrderByDescending(s => s.Count)
            .ToList();

        return new DaxComplexityAnalysisResult
        {
            Availability = AnalysisAvailability.Available(),
            Notes = notes,
            TotalMeasures = totalMeasures,
            MeasuresAnalyzed = perMeasure.Count,
            Measures = perMeasure
                .OrderByDescending(m => m.Score)
                .ThenBy(m => m.MeasureName, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            Distribution = distribution,
            Patterns = patternSummaries
        };
    }

    private string ScoreToLevel(int score)
    {
        if (score >= _config.Scoring.ComparativeBands.HighMinInclusive)
        {
            return "High";
        }

        if (score <= _config.Scoring.ComparativeBands.LowMaxInclusive)
        {
            return "Low";
        }

        return "Medium";
    }

    private sealed record CompiledDaxPattern(string PatternId, Regex Regex, int Weight, string Rationale);
}
