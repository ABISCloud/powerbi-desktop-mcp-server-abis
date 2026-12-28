using System;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Analysis;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Services.Analysis;

public interface IPerformanceRater
{
    PerformanceRating RateMeasure(Measure measure, DaxMeasureComplexity? complexity = null);
    PerformanceRating RatePowerQuery(string tableName, string? mCode);
}

public sealed class PerformanceRater : IPerformanceRater
{
    private static readonly string[] HighCostDaxPatterns =
    {
        "SUMX", "AVERAGEX", "MINX", "MAXX", "FILTER(", "CALCULATE(", "CROSSFILTER", "USERELATIONSHIP", "GENERATE", "NATURALINNERJOIN", "NATURALLEFTOUTERJOIN"
    };

    private static readonly string[] QueryFoldingBlockers =
    {
        "Table.Buffer", "Value.NativeQuery", "List.Generate", "Table.Combine"
    };

    public PerformanceRating RateMeasure(Measure measure, DaxMeasureComplexity? complexity = null)
    {
        if (measure == null) throw new ArgumentNullException(nameof(measure));

        var expression = measure.Expression ?? string.Empty;
        var patterns = new List<string>();
        var scoreAdjustments = 0d;

        foreach (var pattern in HighCostDaxPatterns)
        {
            if (expression.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                patterns.Add(pattern);
                scoreAdjustments -= 0.5;
            }
        }

        var baseRating = complexity == null
            ? 8.0
            : Math.Max(0, 10 - (complexity.Score / 5.0));

        var rating = Math.Clamp(baseRating + scoreAdjustments, 0, 10);

        return new PerformanceRating
        {
            Rating = rating,
            Level = ToLevel(rating),
            Patterns = patterns,
            OptimizationOpportunities = BuildOptimizationHints(patterns)
        };
    }

    public PerformanceRating RatePowerQuery(string tableName, string? mCode)
    {
        if (string.IsNullOrWhiteSpace(tableName))
            throw new ArgumentException("tableName is required", nameof(tableName));

        if (string.IsNullOrWhiteSpace(mCode))
        {
            return PerformanceRating.NotAvailable("Power Query code not provided; cannot compute performance rating.");
        }

        var patterns = new List<string>();
        var rating = 8.0;

        foreach (var blocker in QueryFoldingBlockers)
        {
            if (mCode.IndexOf(blocker, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                patterns.Add(blocker);
                rating -= 1.0;
            }
        }

        if (mCode.IndexOf("Join", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            patterns.Add("Join");
            rating -= 0.5;
        }

        if (mCode.IndexOf("Table.Group", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            patterns.Add("Table.Group");
            rating -= 0.5;
        }

        rating = Math.Clamp(rating, 0, 10);

        return new PerformanceRating
        {
            Rating = rating,
            Level = ToLevel(rating),
            Patterns = patterns,
            OptimizationOpportunities = BuildOptimizationHints(patterns)
        };
    }

    private static string ToLevel(double rating)
    {
        if (rating >= 7.5) return "Good";
        if (rating >= 4.5) return "Medium";
        return "NeedsAttention";
    }

    private static IReadOnlyList<string> BuildOptimizationHints(IEnumerable<string> patterns)
    {
        var hints = new List<string>();

        foreach (var pattern in patterns)
        {
            switch (pattern.ToUpperInvariant())
            {
                case "FILTER(":
                case "CALCULATE(":
                    hints.Add("Review filter granularity; consider KEEPFILTERS to narrow context.");
                    break;
                case "SUMX":
                case "AVERAGEX":
                case "MINX":
                case "MAXX":
                    hints.Add("Iterators detected; consider pre-aggregation or variables to reduce row context.");
                    break;
                case "CROSSFILTER":
                case "USERELATIONSHIP":
                    hints.Add("Relationship manipulation detected; ensure paths are necessary to avoid expensive context transitions.");
                    break;
                case "GENERATE":
                case "NATURALINNERJOIN":
                case "NATURALLEFTOUTERJOIN":
                    hints.Add("Table expansion detected; evaluate need for physical tables instead of complex virtual joins.");
                    break;
                case "TABLE.BUFFER":
                    hints.Add("Table.Buffer blocks folding; use only when absolutely required.");
                    break;
                case "VALUE.NATIVEQUERY":
                    hints.Add("NativeQuery detected; ensure parameters are folded and queries are parameterized.");
                    break;
                case "LIST.GENERATE":
                    hints.Add("List.Generate detected; monitor for large loops and prefer set-based transformations.");
                    break;
                case "TABLE.COMBINE":
                    hints.Add("Table.Combine may materialize; ensure sources fold and consider incremental refresh.");
                    break;
                case "JOIN":
                    hints.Add("Join detected; ensure keys are indexed and folding occurs at source.");
                    break;
                case "TABLE.GROUP":
                    hints.Add("Aggregation in M detected; ensure it folds or is pushed downstream.");
                    break;
            }
        }

        return hints;
    }
}

