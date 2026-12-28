using System.Text.Json;
using PbiMcpServer.Services.Reporting;

namespace PbiMcpServer.Services.Reporting.Write;

public sealed class ReportWriteValidationResult
{
    public List<string> StructuralErrors { get; } = new();
    public List<string> EntityUsageErrors { get; } = new();
    public bool Valid => StructuralErrors.Count == 0 && EntityUsageErrors.Count == 0;
}

/// <summary>
/// Validates a candidate report.json (not yet swapped into place) before report_write_page commits it.
///
/// This is a necessary-but-not-sufficient safety net: it confirms the visuals this call wrote are
/// structurally well-formed and that ReportJsonAnalyzer (the existing reader) recognizes their bound
/// fields. It does NOT prove Power BI Desktop will render the visuals correctly -- prototypeQuery/objects
/// shapes remain unverified against real Desktop output (see ReportVisualJsonBuilder remarks).
/// </summary>
public sealed class ReportWriteValidator
{
    private readonly ReportJsonAnalyzer _analyzer;

    public ReportWriteValidator(ReportJsonAnalyzer analyzer)
    {
        _analyzer = analyzer;
    }

    public ReportWriteValidationResult Validate(string candidateReportJson, string pageName, IReadOnlyList<VisualSpec> writtenVisuals)
    {
        var result = new ReportWriteValidationResult();

        using var doc = JsonDocument.Parse(candidateReportJson);
        var root = doc.RootElement;
        var sections = root.TryGetProperty("sections", out var sectionsEl) && sectionsEl.ValueKind == JsonValueKind.Array
            ? sectionsEl.EnumerateArray().ToList()
            : new List<JsonElement>();

        var matchingSections = sections.Where(s => MatchesPageName(s, pageName)).ToList();
        if (matchingSections.Count != 1)
        {
            result.StructuralErrors.Add($"Expected exactly one section matching page '{pageName}', found {matchingSections.Count}.");
            return result;
        }

        var section = matchingSections[0];
        var visualContainers = section.TryGetProperty("visualContainers", out var vcEl) && vcEl.ValueKind == JsonValueKind.Array
            ? vcEl.EnumerateArray().ToList()
            : new List<JsonElement>();

        var writtenIds = new HashSet<string>(writtenVisuals.Select(v => v.DeterministicId));
        var seenIds = new HashSet<string>();

        foreach (var vc in visualContainers)
        {
            var configString = vc.TryGetProperty("config", out var configEl) && configEl.ValueKind == JsonValueKind.String
                ? configEl.GetString()
                : null;

            if (string.IsNullOrEmpty(configString))
            {
                result.StructuralErrors.Add("A visual container is missing a 'config' string.");
                continue;
            }

            JsonDocument configDoc;
            try
            {
                configDoc = JsonDocument.Parse(configString);
            }
            catch (JsonException)
            {
                result.StructuralErrors.Add("A visual container's 'config' is not valid JSON.");
                continue;
            }

            using (configDoc)
            {
                var configRoot = configDoc.RootElement;
                var name = configRoot.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                    ? nameEl.GetString()
                    : null;

                if (name == null || !writtenIds.Contains(name))
                {
                    continue; // not one of the visuals this call wrote
                }

                if (!seenIds.Add(name))
                {
                    result.StructuralErrors.Add($"Duplicate visual id '{name}' within page '{pageName}'.");
                }

                if (!configRoot.TryGetProperty("singleVisual", out var sv))
                {
                    result.StructuralErrors.Add($"Visual '{name}' is missing 'singleVisual'.");
                    continue;
                }

                var visualType = sv.TryGetProperty("visualType", out var vtEl) && vtEl.ValueKind == JsonValueKind.String
                    ? vtEl.GetString()
                    : null;
                if (visualType == null || !ReportVisualJsonBuilder.SupportedTypes.Contains(visualType))
                {
                    result.StructuralErrors.Add($"Visual '{name}' has unsupported or missing visualType '{visualType}'.");
                }

                if (visualType != null && ReportVisualJsonBuilder.FieldlessTypes.Contains(visualType))
                {
                    continue; // e.g. textbox: no field bindings, so no projections to require
                }

                var hasNonEmptyBucket = sv.TryGetProperty("projections", out var projections)
                    && projections.ValueKind == JsonValueKind.Object
                    && projections.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Array && p.Value.GetArrayLength() > 0);
                if (!hasNonEmptyBucket)
                {
                    result.StructuralErrors.Add($"Visual '{name}' has no non-empty projection buckets.");
                }
            }
        }

        foreach (var missing in writtenIds.Except(seenIds))
        {
            result.StructuralErrors.Add($"Visual '{missing}' was expected to be written but was not found in the candidate document.");
        }

        if (result.StructuralErrors.Count > 0)
        {
            return result;
        }

        var analysis = _analyzer.Analyze(candidateReportJson, detailLevel: "detailed", pageFilter: pageName);
        var page = analysis.Pages.FirstOrDefault();
        if (page?.Visuals == null)
        {
            result.EntityUsageErrors.Add($"ReportJsonAnalyzer could not locate page '{pageName}' or its visuals.");
            return result;
        }

        var observedEntities = page.Visuals.SelectMany(v => v.Entities).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var expectedEntities = writtenVisuals.SelectMany(v => v.Fields).Select(f => f.QueryRef).Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var expected in expectedEntities)
        {
            if (!observedEntities.Contains(expected, StringComparer.OrdinalIgnoreCase))
            {
                result.EntityUsageErrors.Add($"Expected field '{expected}' does not appear in ReportJsonAnalyzer's entity usage for page '{pageName}'.");
            }
        }

        return result;
    }

    private static bool MatchesPageName(JsonElement section, string pageName)
    {
        var name = section.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String ? nameEl.GetString() : null;
        var displayName = section.TryGetProperty("displayName", out var dnEl) && dnEl.ValueKind == JsonValueKind.String ? dnEl.GetString() : null;
        return string.Equals(name, pageName, StringComparison.OrdinalIgnoreCase) || string.Equals(displayName, pageName, StringComparison.OrdinalIgnoreCase);
    }
}
