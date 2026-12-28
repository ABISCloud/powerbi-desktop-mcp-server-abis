using System;
using System.Linq;
using System.Text.Json.Nodes;
using PbiMcpServer.Models.Documentation.Metadata;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Extracts quality context from ABIS CodeQuality analysis.
/// </summary>
public class QualityContextExtractor
{
    public QualityContext ExtractTableQualityContext(string tableName, JsonNode? codeQualityContext)
    {
        var quality = new QualityContext();
        if (codeQualityContext == null) return quality;

        var tables = codeQualityContext["codeQualityAnalysis"]?["tables"] as JsonArray;
        if (tables == null) return quality;

        var match = tables.FirstOrDefault(node =>
            node?["tableName"]?.GetValue<string>()?.Equals(tableName, StringComparison.OrdinalIgnoreCase) == true);

        if (match == null) return quality;

        PopulateQuality(match, quality);
        return quality;
    }

    public QualityContext ExtractMeasureQualityContext(string tableName, string measureName, JsonNode? codeQualityContext)
    {
        var quality = new QualityContext();
        if (codeQualityContext == null) return quality;

        var measures = codeQualityContext["codeQualityAnalysis"]?["measures"] as JsonArray;
        if (measures == null) return quality;

        var match = measures.FirstOrDefault(node =>
            node?["tableName"]?.GetValue<string>()?.Equals(tableName, StringComparison.OrdinalIgnoreCase) == true &&
            node?["measureName"]?.GetValue<string>()?.Equals(measureName, StringComparison.OrdinalIgnoreCase) == true);

        if (match == null) return quality;

        PopulateQuality(match, quality);
        return quality;
    }

    private static void PopulateQuality(JsonNode node, QualityContext quality)
    {
        var maintainability = node["maintainability"];
        quality.MaintainabilityScore = maintainability?["score"]?.GetValue<double?>();
        quality.MaintainabilityLevel = maintainability?["level"]?.GetValue<string>();

        var performance = node["performance"];
        quality.PerformanceRating = performance?["rating"]?.GetValue<double?>();

        var violations = performance?["bestPractices"] ?? node["bestPractices"];
        if (violations is JsonObject vObj)
        {
            AppendArrayValues(vObj["violations"], quality.BestPracticeViolations);
            AppendArrayValues(vObj["warnings"], quality.BestPracticeViolations);
        }

        var optimization = performance?["optimizationOpportunities"] ?? node["performance"]?["optimizationOpportunities"];
        AppendArrayValues(optimization, quality.OptimizationOpportunities);
    }

    private static void AppendArrayValues(JsonNode? node, System.Collections.Generic.List<string> target)
    {
        if (node is not JsonArray array) return;
        foreach (var item in array)
        {
            var text = item?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(text))
                target.Add(text);
        }
    }
}

