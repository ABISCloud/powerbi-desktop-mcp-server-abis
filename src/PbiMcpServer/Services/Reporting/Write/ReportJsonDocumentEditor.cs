using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PbiMcpServer.Services.Reporting.Write;

/// <summary>
/// Mutates a report.json document tree (via System.Text.Json.Nodes, not the read-only JsonDocument
/// used by ReportJsonAnalyzer) to upsert or replace a page's visualContainers.
/// </summary>
public sealed class ReportJsonDocumentEditor
{
    public JsonNode ReadDocument(string reportJson)
    {
        return JsonNode.Parse(reportJson) ?? throw new InvalidOperationException("report.json parsed to a null document.");
    }

    public void UpsertPage(JsonNode root, PageWriteSpec spec, IReadOnlyList<JsonObject> builtVisualContainers)
    {
        var rootObject = root.AsObject();
        if (rootObject["sections"] is not JsonArray sections)
        {
            sections = new JsonArray();
            rootObject["sections"] = sections;
        }

        var section = sections
            .Select(s => s?.AsObject())
            .FirstOrDefault(s => s != null && MatchesPageName(s, spec.PageName));

        if (section == null)
        {
            var nextOrdinal = sections
                .Select(s => s?.AsObject()?["ordinal"]?.GetValue<int>() ?? 0)
                .DefaultIfEmpty(-1)
                .Max() + 1;

            section = new JsonObject
            {
                ["name"] = $"ReportSection{Guid.NewGuid():N}",
                ["displayName"] = spec.PageName,
                ["ordinal"] = nextOrdinal,
                ["width"] = spec.PageWidth ?? 1280,
                ["height"] = spec.PageHeight ?? 720,
                ["visualContainers"] = new JsonArray()
            };
            sections.Add(section);
        }
        else
        {
            if (spec.PageWidth.HasValue)
            {
                section["width"] = spec.PageWidth.Value;
            }
            if (spec.PageHeight.HasValue)
            {
                section["height"] = spec.PageHeight.Value;
            }
        }

        ApplyPageFills(section, spec);

        if (section["visualContainers"] is not JsonArray existingVisuals)
        {
            existingVisuals = new JsonArray();
            section["visualContainers"] = existingVisuals;
        }

        if (string.Equals(spec.Mode, "replace_page", StringComparison.OrdinalIgnoreCase))
        {
            section["visualContainers"] = new JsonArray(builtVisualContainers.Select(v => (JsonNode)v.DeepClone()).ToArray());
            return;
        }

        // upsert: replace any existing container whose config.name matches a newly-generated id, append the rest.
        var newIds = new HashSet<string>(spec.Visuals.Select(v => v.DeterministicId));
        var remaining = new JsonArray();
        foreach (var vc in existingVisuals)
        {
            var id = TryGetConfigName(vc?.AsObject());
            if (id == null || !newIds.Contains(id))
            {
                remaining.Add(vc?.DeepClone());
            }
        }

        foreach (var built in builtVisualContainers)
        {
            remaining.Add(built.DeepClone());
        }

        section["visualContainers"] = remaining;
    }

    /// <summary>
    /// Writes section-level background (canvas) / outspace (wallpaper) solid fills using the
    /// expr-Literal shape Desktop itself emits: colors as quoted string literals, numbers with
    /// a 'D' suffix. Existing section objects keys other than the ones set here are preserved.
    /// </summary>
    private static void ApplyPageFills(JsonObject section, PageWriteSpec spec)
    {
        if (spec.Background == null && spec.Wallpaper == null)
        {
            return;
        }

        if (section["objects"] is not JsonObject objects)
        {
            objects = new JsonObject();
            section["objects"] = objects;
        }

        if (spec.Background != null)
        {
            objects["background"] = FillObjectArray(spec.Background);
        }
        if (spec.Wallpaper != null)
        {
            objects["outspace"] = FillObjectArray(spec.Wallpaper);
        }
    }

    private static JsonArray FillObjectArray(PageFillSpec fill)
    {
        return new JsonArray
        {
            new JsonObject
            {
                ["properties"] = new JsonObject
                {
                    ["color"] = new JsonObject
                    {
                        ["solid"] = new JsonObject
                        {
                            ["color"] = new JsonObject
                            {
                                ["expr"] = new JsonObject
                                {
                                    ["Literal"] = new JsonObject { ["Value"] = $"'{fill.Color}'" }
                                }
                            }
                        }
                    },
                    ["transparency"] = new JsonObject
                    {
                        ["expr"] = new JsonObject
                        {
                            // Power BI literals use '.' as the decimal separator whatever the machine's locale.
                            ["Literal"] = new JsonObject { ["Value"] = fill.Transparency.ToString("0.##", CultureInfo.InvariantCulture) + "D" }
                        }
                    }
                }
            }
        };
    }

    public string Serialize(JsonNode root)
    {
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
    }

    private static bool MatchesPageName(JsonObject section, string pageName)
    {
        var name = section["name"]?.GetValue<string>();
        var displayName = section["displayName"]?.GetValue<string>();
        return string.Equals(name, pageName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(displayName, pageName, StringComparison.OrdinalIgnoreCase);
    }

    private static string? TryGetConfigName(JsonObject? vc)
    {
        var configString = vc?["config"]?.GetValue<string>();
        if (string.IsNullOrEmpty(configString))
        {
            return null;
        }

        try
        {
            var configNode = JsonNode.Parse(configString);
            return configNode?["name"]?.GetValue<string>();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
