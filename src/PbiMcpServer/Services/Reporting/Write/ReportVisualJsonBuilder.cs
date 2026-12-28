using System.Globalization;
using System.Text.Json.Nodes;

namespace PbiMcpServer.Services.Reporting.Write;

/// <summary>
/// Builds the report.json visualContainer JSON for a supported visual type from a VisualSpec.
///
/// Confidence levels (see report_write_page design plan for detail):
///  - CONFIDENT: outer x/y/z/width/height, config.name, config.layouts[0].position,
///    singleVisual.visualType, singleVisual.projections.&lt;bucket&gt;[].queryRef -- these are what
///    ReportJsonAnalyzer actually reads and what community documentation consistently describes.
///  - BEST GUESS, UNVERIFIED against real Desktop output: singleVisual.prototypeQuery.{From,Select}
///    shape and per-visual-type bucket names. Desktop may still open a file with a wrong
///    prototypeQuery shape, but the visual could render blank/broken -- this is exactly why
///    report_write_page's response always carries a warning and a manual Desktop verification
///    gate exists before this should be trusted.
///
/// Bucket shapes per type (community-documented):
///  - card / slicer / tableEx / multiRowCard: Values
///  - clusteredColumnChart / lineChart / barChart / clusteredBarChart: Category + Y
///  - scatterChart: Category + X + Y
///  - textbox: no query at all; content lives in objects.general[0].properties.paragraphs
/// </summary>
public static class ReportVisualJsonBuilder
{
    public static readonly IReadOnlyList<string> SupportedTypes = new[]
    {
        "card", "slicer", "clusteredColumnChart",
        "lineChart", "barChart", "clusteredBarChart", "scatterChart",
        "tableEx", "multiRowCard", "textbox"
    };

    /// <summary>Types that carry no field bindings and therefore no projections/prototypeQuery.</summary>
    public static readonly IReadOnlyList<string> FieldlessTypes = new[] { "textbox" };

    public static JsonObject Build(VisualSpec spec)
    {
        var config = spec.Type switch
        {
            "card" => BuildValuesVisual(spec, "card", exactlyOneField: true),
            "slicer" => BuildValuesVisual(spec, "slicer", exactlyOneField: true),
            "tableEx" => BuildValuesVisual(spec, "tableEx", exactlyOneField: false),
            "multiRowCard" => BuildValuesVisual(spec, "multiRowCard", exactlyOneField: false),
            "clusteredColumnChart" => BuildCategoryYVisual(spec, "clusteredColumnChart"),
            "lineChart" => BuildCategoryYVisual(spec, "lineChart"),
            "barChart" => BuildCategoryYVisual(spec, "barChart"),
            "clusteredBarChart" => BuildCategoryYVisual(spec, "clusteredBarChart"),
            "scatterChart" => BuildScatterChart(spec),
            "textbox" => BuildTextbox(spec),
            _ => throw new ArgumentException($"Unsupported visual type '{spec.Type}'. Supported: {string.Join(", ", SupportedTypes)}")
        };

        var configJson = config.ToJsonString();

        return new JsonObject
        {
            ["x"] = spec.X,
            ["y"] = spec.Y,
            ["z"] = 0,
            ["width"] = spec.Width,
            ["height"] = spec.Height,
            ["config"] = configJson
        };
    }

    private static JsonObject BuildShell(VisualSpec spec, string visualType, JsonObject? projections, JsonObject? prototypeQuery)
    {
        var singleVisual = new JsonObject { ["visualType"] = visualType };
        if (projections != null)
        {
            singleVisual["projections"] = projections;
        }
        if (prototypeQuery != null)
        {
            singleVisual["prototypeQuery"] = prototypeQuery;
        }
        singleVisual["objects"] = new JsonObject();

        var shell = new JsonObject
        {
            ["name"] = spec.DeterministicId,
            ["layouts"] = new JsonArray
            {
                new JsonObject
                {
                    ["id"] = 0,
                    ["position"] = new JsonObject
                    {
                        ["x"] = spec.X,
                        ["y"] = spec.Y,
                        ["z"] = 0,
                        ["width"] = spec.Width,
                        ["height"] = spec.Height,
                        ["tabOrder"] = 0
                    }
                }
            },
            ["singleVisual"] = singleVisual
        };

        MergeObjects(singleVisual, spec.Objects);
        return shell;
    }

    /// <summary>
    /// Merges caller-supplied raw formatting into singleVisual.objects, key by key
    /// (caller wins on conflict). Contents are passed through uninterpreted.
    /// </summary>
    private static void MergeObjects(JsonObject singleVisual, JsonObject? callerObjects)
    {
        if (callerObjects == null || callerObjects.Count == 0)
        {
            return;
        }

        var objects = (JsonObject)singleVisual["objects"]!;
        foreach (var (key, value) in callerObjects)
        {
            objects[key] = value?.DeepClone();
        }
    }

    private static JsonArray ProjectionBucket(params FieldRef[] fields)
    {
        var array = new JsonArray();
        foreach (var field in fields)
        {
            array.Add(new JsonObject { ["queryRef"] = field.QueryRef });
        }
        return array;
    }

    /// <summary>
    /// BEST GUESS: From/Select entries using Measure/Column + SourceRef + Property nesting,
    /// a widely-documented but unverified shape for report.json's query DSL.
    /// </summary>
    private static JsonObject PrototypeQuery(IReadOnlyList<FieldRef> fields)
    {
        var from = new JsonArray();
        var select = new JsonArray();

        var sourceAliasByTable = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in fields)
        {
            if (!sourceAliasByTable.ContainsKey(field.Table))
            {
                var alias = NextAlias(sourceAliasByTable.Count);
                sourceAliasByTable[field.Table] = alias;
                from.Add(new JsonObject { ["Name"] = alias, ["Entity"] = field.Table, ["Type"] = 0 });
            }
        }

        foreach (var field in fields)
        {
            var alias = sourceAliasByTable[field.Table];
            var selectEntry = new JsonObject { ["Name"] = field.QueryRef };
            var expression = new JsonObject { ["SourceRef"] = new JsonObject { ["Source"] = alias } };

            if (field.Kind == FieldKind.Measure)
            {
                selectEntry["Measure"] = new JsonObject { ["Expression"] = expression, ["Property"] = field.Name };
            }
            else
            {
                selectEntry["Column"] = new JsonObject { ["Expression"] = expression, ["Property"] = field.Name };
            }

            select.Add(selectEntry);
        }

        return new JsonObject { ["Version"] = 2, ["From"] = from, ["Select"] = select };
    }

    private static string NextAlias(int index) => ((char)('a' + index)).ToString();

    private static JsonObject BuildValuesVisual(VisualSpec spec, string visualType, bool exactlyOneField)
    {
        if (exactlyOneField && spec.Fields.Count != 1)
        {
            throw new ArgumentException($"{visualType} requires exactly 1 field.");
        }
        if (spec.Fields.Count == 0)
        {
            throw new ArgumentException($"{visualType} requires at least 1 field.");
        }

        var projections = new JsonObject { ["Values"] = ProjectionBucket(spec.Fields.ToArray()) };
        return BuildShell(spec, visualType, projections, PrototypeQuery(spec.Fields));
    }

    private static JsonObject BuildCategoryYVisual(VisualSpec spec, string visualType)
    {
        if (spec.Fields.Count < 2)
        {
            throw new ArgumentException($"{visualType} requires at least 2 fields: a category and a value.");
        }

        var category = spec.Fields[0];
        var values = spec.Fields.Skip(1).ToArray();
        var projections = new JsonObject
        {
            ["Category"] = ProjectionBucket(category),
            ["Y"] = ProjectionBucket(values)
        };
        return BuildShell(spec, visualType, projections, PrototypeQuery(spec.Fields));
    }

    private static JsonObject BuildScatterChart(VisualSpec spec)
    {
        if (spec.Fields.Count < 3)
        {
            throw new ArgumentException("scatterChart requires at least 3 fields in order: Category, X, Y.");
        }

        var projections = new JsonObject
        {
            ["Category"] = ProjectionBucket(spec.Fields[0]),
            ["X"] = ProjectionBucket(spec.Fields[1]),
            ["Y"] = ProjectionBucket(spec.Fields.Skip(2).ToArray())
        };
        return BuildShell(spec, "scatterChart", projections, PrototypeQuery(spec.Fields));
    }

    private static JsonObject BuildTextbox(VisualSpec spec)
    {
        if (string.IsNullOrWhiteSpace(spec.Text))
        {
            throw new ArgumentException("textbox requires non-empty 'text'.");
        }

        var paragraphs = new JsonArray();
        foreach (var line in spec.Text.Replace("\r\n", "\n").Split('\n'))
        {
            var textRun = new JsonObject { ["value"] = line };
            var textStyle = new JsonObject();
            if (spec.TextFontSize.HasValue)
            {
                // '.' as the decimal separator whatever the machine's locale ("10.5pt", never "10,5pt").
                textStyle["fontSize"] = spec.TextFontSize.Value.ToString("0.##", CultureInfo.InvariantCulture) + "pt";
            }
            if (!string.IsNullOrWhiteSpace(spec.TextColor))
            {
                textStyle["color"] = spec.TextColor;
            }
            if (textStyle.Count > 0)
            {
                textRun["textStyle"] = textStyle;
            }
            paragraphs.Add(new JsonObject { ["textRuns"] = new JsonArray { textRun } });
        }

        var shell = BuildShell(spec, "textbox", projections: null, prototypeQuery: null);
        var objects = (JsonObject)shell["singleVisual"]!["objects"]!;

        // Caller-supplied objects.general (via MergeObjects in BuildShell) wins over generated text.
        if (!objects.ContainsKey("general"))
        {
            objects["general"] = new JsonArray
            {
                new JsonObject { ["properties"] = new JsonObject { ["paragraphs"] = paragraphs } }
            };
        }

        return shell;
    }
}
