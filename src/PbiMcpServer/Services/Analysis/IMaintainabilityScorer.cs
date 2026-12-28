using System;
using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Analysis;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Services.Analysis;

public interface IMaintainabilityScorer
{
    MaintainabilityScore ScoreMeasure(Measure measure, DaxMeasureComplexity? complexity = null, int? dependencyCount = null);
    MaintainabilityScore ScorePowerQuery(string tableName, string? mCode, int? stepCount = null, bool hasDescription = false);
}

public sealed class MaintainabilityScorer : IMaintainabilityScorer
{
    private const int MaxComplexityCap = 30;
    private const int MaxDependencyCap = 40;

    public MaintainabilityScore ScoreMeasure(Measure measure, DaxMeasureComplexity? complexity = null, int? dependencyCount = null)
    {
        if (measure == null) throw new ArgumentNullException(nameof(measure));

        var expression = measure.Expression ?? string.Empty;

        var normalizedComplexity = NormalizeComplexity(complexity?.Score);
        var readability = CalculateReadability(expression);
        var documentation = string.IsNullOrWhiteSpace(measure.Description) ? 2d : 10d;
        var dependencies = NormalizeDependencies(dependencyCount ?? CountReferences(expression));

        var score = Math.Clamp(
            (10 - normalizedComplexity) * 0.3 +
            readability * 0.3 +
            documentation * 0.2 +
            (10 - dependencies) * 0.2,
            0,
            10);

        return new MaintainabilityScore
        {
            Score = score,
            Level = ToLevel(score),
            Factors = new MaintainabilityFactors
            {
                Complexity = normalizedComplexity,
                Readability = readability,
                Documentation = documentation,
                Dependencies = dependencies
            }
        };
    }

    public MaintainabilityScore ScorePowerQuery(string tableName, string? mCode, int? stepCount = null, bool hasDescription = false)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("tableName is required", nameof(tableName));

        if (string.IsNullOrWhiteSpace(mCode))
        {
            return MaintainabilityScore.NotAvailable("Power Query code not provided; cannot compute maintainability.");
        }

        var normalizedComplexity = NormalizeMComplexity(mCode, stepCount);
        var readability = CalculateMReadability(mCode);
        var documentation = hasDescription ? 10d : 4d;
        var dependencies = 5d;

        var score = Math.Clamp(
            (10 - normalizedComplexity) * 0.3 +
            readability * 0.3 +
            documentation * 0.2 +
            (10 - dependencies) * 0.2,
            0,
            10);

        return new MaintainabilityScore
        {
            Score = score,
            Level = ToLevel(score),
            Factors = new MaintainabilityFactors
            {
                Complexity = normalizedComplexity,
                Readability = readability,
                Documentation = documentation,
                Dependencies = dependencies
            }
        };
    }

    private static double NormalizeComplexity(int? score)
    {
        if (score == null) return 5d;
        var capped = Math.Min(score.Value, MaxComplexityCap);
        return Math.Round((capped / (double)MaxComplexityCap) * 10, 2);
    }

    private static double NormalizeDependencies(int count)
    {
        var capped = Math.Min(count, MaxDependencyCap);
        return Math.Round((capped / (double)MaxDependencyCap) * 10, 2);
    }

    private static double NormalizeMComplexity(string mCode, int? stepCount)
    {
        var steps = stepCount ?? CountMSteps(mCode);
        var capped = Math.Min(steps, 40);
        return Math.Round((capped / 40d) * 10, 2);
    }

    private static double CalculateReadability(string expression)
    {
        if (string.IsNullOrWhiteSpace(expression)) return 2d;

        var length = expression.Length;
        var varCount = CountOccurrences(expression, "VAR ");
        var lineCount = expression.Split(new[] { '\n' }).Length;

        var lengthPenalty = Math.Min(length / 500.0, 6);
        var varBoost = Math.Min(varCount * 0.8, 4);
        var linePenalty = Math.Min(Math.Max(lineCount - 20, 0) * 0.1, 3);

        var baseScore = 10 - lengthPenalty - linePenalty + varBoost;
        return Math.Clamp(Math.Round(baseScore, 2), 0, 10);
    }

    private static double CalculateMReadability(string mCode)
    {
        if (string.IsNullOrWhiteSpace(mCode)) return 2d;

        var lineCount = mCode.Split(new[] { '\n' }).Length;
        var commentBoost = CountOccurrences(mCode, "//") > 0 ? 1.0 : 0.0;
        var stepPenalty = Math.Min(Math.Max(lineCount - 80, 0) * 0.05, 4);

        var baseScore = 9 - stepPenalty + commentBoost;
        return Math.Clamp(Math.Round(baseScore, 2), 0, 10);
    }

    private static int CountReferences(string expression) => CountOccurrences(expression, "[");

    private static int CountMSteps(string mCode) =>
        mCode.Split('\n').Count(line => line.TrimStart().StartsWith("#\"") || line.Contains("="));

    private static int CountOccurrences(string text, string value)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(value)) return 0;
        var count = 0;
        var idx = 0;
        while ((idx = text.IndexOf(value, idx, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            count++;
            idx += value.Length;
        }
        return count;
    }

    private static string ToLevel(double score)
    {
        if (score >= 7.5) return "High";
        if (score >= 4.5) return "Medium";
        return "Low";
    }
}

