using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace PbiMcpServer.Services.Reporting;

/// <summary>
/// Parses Power BI report.json directly without requiring the ABIS TOON slice.
/// Extracts page structure, visual layout, and entity usage from the report file.
/// </summary>
public sealed class ReportJsonAnalyzer
{
    public ReportAnalysisResult Analyze(string reportJson, string detailLevel = "summary", string? pageFilter = null)
    {
        using var doc = JsonDocument.Parse(reportJson);
        var root = doc.RootElement;

        var sections = root.TryGetProperty("sections", out var sectionsEl) &&
                       sectionsEl.ValueKind == JsonValueKind.Array
            ? sectionsEl.EnumerateArray().ToList()
            : new List<JsonElement>();

        var pages = new List<PageResult>();
        var entityUsageCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        foreach (var section in sections)
        {
            var pageId = section.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? nameEl.GetString() ?? string.Empty
                : string.Empty;
            var displayName = section.TryGetProperty("displayName", out var dnEl) && dnEl.ValueKind == JsonValueKind.String
                ? dnEl.GetString() ?? pageId
                : pageId;

            if (pageFilter != null &&
                !string.Equals(pageId, pageFilter, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(displayName, pageFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var ordinal = section.TryGetProperty("ordinal", out var ordEl) && ordEl.ValueKind == JsonValueKind.Number
                ? ordEl.GetInt32()
                : 0;
            var width = section.TryGetProperty("width", out var wEl) && wEl.ValueKind == JsonValueKind.Number
                ? wEl.GetDouble()
                : 1280;
            var height = section.TryGetProperty("height", out var hEl) && hEl.ValueKind == JsonValueKind.Number
                ? hEl.GetDouble()
                : 720;

            var visualContainers = section.TryGetProperty("visualContainers", out var visualsEl) &&
                                   visualsEl.ValueKind == JsonValueKind.Array
                ? visualsEl.EnumerateArray().ToList()
                : new List<JsonElement>();

            var visuals = new List<VisualResult>();
            var visualTypeCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var vc in visualContainers)
            {
                var x = ReadDouble(vc, "x");
                var y = ReadDouble(vc, "y");
                var z = ReadDouble(vc, "z");
                var vcWidth = ReadDouble(vc, "width");
                var vcHeight = ReadDouble(vc, "height");

                string? visualType = null;
                var entities = new List<string>();

                if (vc.TryGetProperty("config", out var configEl) && configEl.ValueKind == JsonValueKind.String)
                {
                    var configJson = configEl.GetString();
                    if (!string.IsNullOrEmpty(configJson))
                    {
                        try
                        {
                            using var configDoc = JsonDocument.Parse(configJson);
                            var configRoot = configDoc.RootElement;

                            if (configRoot.TryGetProperty("singleVisual", out var sv))
                            {
                                if (sv.TryGetProperty("visualType", out var vtEl) && vtEl.ValueKind == JsonValueKind.String)
                                    visualType = vtEl.GetString();

                                if (sv.TryGetProperty("projections", out var projections) &&
                                    projections.ValueKind == JsonValueKind.Object)
                                {
                                    foreach (var bucket in projections.EnumerateObject())
                                    {
                                        if (bucket.Value.ValueKind != JsonValueKind.Array) continue;
                                        foreach (var proj in bucket.Value.EnumerateArray())
                                        {
                                            if (proj.TryGetProperty("queryRef", out var qr) &&
                                                qr.ValueKind == JsonValueKind.String)
                                            {
                                                var entityRef = qr.GetString();
                                                if (!string.IsNullOrEmpty(entityRef))
                                                    entities.Add(entityRef);
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        catch (JsonException)
                        {
                        }
                    }
                }

                // Also parse dataTransforms for additional field references
                if (vc.TryGetProperty("dataTransforms", out var dtEl) && dtEl.ValueKind == JsonValueKind.String)
                {
                    var dtJson = dtEl.GetString();
                    if (!string.IsNullOrEmpty(dtJson))
                    {
                        try
                        {
                            using var dtDoc = JsonDocument.Parse(dtJson);
                            ExtractQueryRefsFromDataTransforms(dtDoc.RootElement, entities);
                        }
                        catch (JsonException)
                        {
                        }
                    }
                }

                var distinctEntities = entities.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

                foreach (var entity in distinctEntities)
                {
                    entityUsageCounts.TryGetValue(entity, out var count);
                    entityUsageCounts[entity] = count + 1;
                }

                if (visualType != null)
                {
                    visualTypeCounts.TryGetValue(visualType, out var tc);
                    visualTypeCounts[visualType] = tc + 1;
                }

                visuals.Add(new VisualResult
                {
                    VisualType = visualType,
                    X = x,
                    Y = y,
                    Z = (int)z,
                    Width = vcWidth,
                    Height = vcHeight,
                    Entities = distinctEntities
                });
            }

            pages.Add(new PageResult
            {
                PageId = pageId,
                DisplayName = displayName,
                Ordinal = ordinal,
                Width = width,
                Height = height,
                VisualCount = visuals.Count,
                VisualTypes = visualTypeCounts,
                Visuals = detailLevel == "detailed" ? visuals : null
            });
        }

        var sortedEntityUsage = entityUsageCounts
            .OrderByDescending(kv => kv.Value)
            .Select(kv => new EntityUsageEntry { Entity = kv.Key, VisualCount = kv.Value })
            .ToList();

        return new ReportAnalysisResult
        {
            PageCount = pages.Count,
            Pages = pages,
            EntityUsage = sortedEntityUsage,
            DetailLevel = detailLevel
        };
    }

    private static void ExtractQueryRefsFromDataTransforms(JsonElement element, List<string> entities)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in element.EnumerateObject())
            {
                if (prop.Name == "queryRef" && prop.Value.ValueKind == JsonValueKind.String)
                {
                    var val = prop.Value.GetString();
                    if (!string.IsNullOrEmpty(val))
                        entities.Add(val);
                }
                else
                {
                    ExtractQueryRefsFromDataTransforms(prop.Value, entities);
                }
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
                ExtractQueryRefsFromDataTransforms(item, entities);
        }
    }

    private static double ReadDouble(JsonElement el, string key)
    {
        return el.TryGetProperty(key, out var prop) && prop.ValueKind == JsonValueKind.Number
            ? prop.GetDouble()
            : 0;
    }
}

public sealed class ReportAnalysisResult
{
    public int PageCount { get; init; }
    public List<PageResult> Pages { get; init; } = new();
    public List<EntityUsageEntry> EntityUsage { get; init; } = new();
    public string DetailLevel { get; init; } = "summary";
}

public sealed class PageResult
{
    public string PageId { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public int Ordinal { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public int VisualCount { get; init; }
    public Dictionary<string, int> VisualTypes { get; init; } = new();
    public List<VisualResult>? Visuals { get; init; }
}

public sealed class VisualResult
{
    public string? VisualType { get; init; }
    public double X { get; init; }
    public double Y { get; init; }
    public int Z { get; init; }
    public double Width { get; init; }
    public double Height { get; init; }
    public List<string> Entities { get; init; } = new();
}

public sealed class EntityUsageEntry
{
    public string Entity { get; init; } = string.Empty;
    public int VisualCount { get; init; }
}
