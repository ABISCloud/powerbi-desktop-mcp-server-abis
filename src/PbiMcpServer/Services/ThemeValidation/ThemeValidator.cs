using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Json.Schema;

namespace PbiMcpServer.Services.ThemeValidation;

public sealed record ThemeValidationError(
    string Path,
    string Keyword,
    string Message,
    string SchemaPath,
    string? Hint);

public sealed record ThemeValidationResult(
    bool Valid,
    IReadOnlyList<ThemeValidationError> Errors);

/// <summary>
/// Validates a Power BI report theme against the embedded schema and
/// enriches validation output with concise fix hints for common failures.
/// </summary>
public sealed class ThemeValidator
{
    private static readonly HashSet<string> AllowedTextClasses = new(StringComparer.Ordinal)
    {
        "title", "label", "callout", "header", "largeTitle", "dataTitle", "boldLabel",
        "largeLabel", "largeLightLabel", "lightLabel", "semiboldLabel", "smallLabel",
        "smallLightLabel", "smallDataLabel"
    };

    private static readonly HashSet<string> AllowedVisualStyles = new(StringComparer.Ordinal)
    {
        "report", "page", "filter", "group", "actionButton", "bookmarkNavigator", "textbox",
        "pageNavigator", "shape", "barChart", "columnChart", "clusteredBarChart",
        "clusteredColumnChart", "hundredPercentStackedBarChart", "hundredPercentStackedColumnChart",
        "lineChart", "areaChart", "stackedAreaChart", "hundredPercentStackedAreaChart",
        "lineStackedColumnComboChart", "lineClusteredColumnComboChart", "ribbonChart",
        "waterfallChart", "funnel", "scatterChart", "pieChart", "donutChart", "treemap", "map",
        "filledMap", "shapeMap", "azureMap", "gauge", "cardVisual", "card", "multiRowCard",
        "kpi", "slicer", "tableEx", "pivotTable", "scriptVisual", "pythonVisual",
        "keyDriversVisual", "decompositionTreeVisual", "qnaVisual", "aiNarratives", "scorecard",
        "rdlVisual", "advancedSlicerVisual", "textSlicer", "listSlicer", "image"
    };

    // All top-level property names permitted by the schema (additionalProperties: false).
    private static readonly HashSet<string> AllowedTopLevelKeys = new(StringComparer.Ordinal)
    {
        "$schema", "name", "visualStyles", "dataColors", "icons", "textClasses",
        "foreground", "firstLevelElements", "secondLevelElements", "thirdLevelElements",
        "fourthLevelElements", "background", "secondaryBackground",
        "good", "neutral", "bad", "maximum", "center", "minimum", "null", "accent",
        "tableAccent", "foregroundLight", "foregroundDark",
        "foregroundNeutralLight", "foregroundNeutralDark",
        "foregroundNeutralSecondary", "foregroundNeutralSecondaryAlt", "foregroundNeutralSecondaryAlt2",
        "foregroundNeutralTertiary", "foregroundNeutralTertiaryAlt",
        "foregroundSelected", "foregroundButton",
        "backgroundLight", "backgroundNeutral", "backgroundDark",
        "hyperlink", "visitedHyperlink", "shapeStroke", "disabledText", "mapPushpin"
    };

    // Property names that are illegal anywhere in the theme and their replacements.
    private static readonly Dictionary<string, string> BannedPropertyHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["fontFamily"]         = "Rename 'fontFamily' to 'fontFace'.",
        ["fontColor"]          = "Rename 'fontColor' to 'color' and wrap the value in fill syntax: { \"solid\": { \"color\": \"#RRGGBB\" } }.",
        ["backColor"]          = "Replace 'backColor' with 'background' using fill syntax: { \"solid\": { \"color\": \"#RRGGBB\" } }.",
        ["backColorAlternate"] = "Replace 'backColorAlternate' with a schema-supported 'background' alternative.",
    };

    private static readonly Regex HexColorRegex =
        new(@"^#([0-9A-Fa-f]{3}|[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$", RegexOptions.Compiled);

    private readonly JsonSchema _schema;

    public ThemeValidator(JsonSchema? schema = null)
    {
        _schema = schema ?? ThemeSchemaLoader.GetSchema();
    }

    public ThemeValidationResult ValidateJsonText(string themeJson)
    {
        if (string.IsNullOrWhiteSpace(themeJson))
        {
            return new ThemeValidationResult(false, new[]
            {
                new ThemeValidationError("/", "syntax", "Theme JSON is empty.", "", null)
            });
        }

        JsonNode? themeNode;
        try
        {
            themeNode = JsonNode.Parse(themeJson);
        }
        catch (JsonException ex)
        {
            return new ThemeValidationResult(false, new[]
            {
                new ThemeValidationError("/", "syntax", ex.Message, "", null)
            });
        }

        return ValidateNode(themeNode);
    }

    public ThemeValidationResult ValidateElement(JsonElement themeElement)
    {
        return ValidateJsonText(themeElement.GetRawText());
    }

    private ThemeValidationResult ValidateNode(JsonNode? themeNode)
    {
        if (themeNode is null)
        {
            return new ThemeValidationResult(false, new[]
            {
                new ThemeValidationError("/", "syntax", "Theme JSON resolved to null.", "", null)
            });
        }

        // --- Fast structural pre-check (O(n), no schema evaluation) ---
        // Catches the violations that cause exponential schema evaluation cost,
        // most importantly visualStyles.* which makes the validator time out.
        var fastErrors = FastStructuralCheck(themeNode);
        if (fastErrors.Count > 0)
            return new ThemeValidationResult(false, fastErrors);

        // --- Full JSON-Schema evaluation (only reached for structurally clean themes) ---
        var evaluation = _schema.Evaluate(themeNode, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List
        });

        if (evaluation.IsValid)
            return new ThemeValidationResult(true, Array.Empty<ThemeValidationError>());

        var invalidLeaves = new List<EvaluationResults>();
        CollectInvalidLeaves(evaluation, invalidLeaves);

        var errors = invalidLeaves
            .Select(leaf =>
            {
                var path = NormalizePath(ReadPropertyAsString(leaf, "InstanceLocation"));
                var keyword = ReadKeyword(leaf);
                var message = ReadMessage(leaf);
                var schemaPath = ReadPropertyAsString(leaf, "SchemaLocation");
                var hint = BuildSchemaHint(path, keyword, message, themeNode);
                return new ThemeValidationError(path, keyword, message, schemaPath, hint);
            })
            // Container/structural keyword nodes (e.g. "items", "dataColors") legitimately carry no
            // per-value message of their own in JsonSchema.Net's flattened OutputFormat.List output -- the
            // real message lives on a sibling leaf at the same InstanceLocation. Previously this showed up
            // as the literal .NET type name "Json.Schema.EvaluationResults" (EvaluationResults has no
            // ToString() override, so the reflection-based message lookup's final fallback was
            // `node.ToString()`). Drop the generic-fallback duplicate wherever a specific message already
            // exists for the same path; keep it only when it's the sole entry (better than nothing).
            .GroupBy(e => e.Path)
            .SelectMany(g => g.Any(e => e.Message != NoDetailAvailableMessage) ? g.Where(e => e.Message != NoDetailAvailableMessage) : g)
            .OrderBy(e => e.Path, StringComparer.Ordinal)
            .ThenBy(e => e.Keyword, StringComparer.Ordinal)
            .ThenBy(e => e.Message, StringComparer.Ordinal)
            .ToList();

        return new ThemeValidationResult(false, errors);
    }

    private const string NoDetailAvailableMessage = "Schema validation failed at this location; no per-value detail was available for this keyword (see other reported errors at the same path).";

    // -------------------------------------------------------------------------
    // Fast structural pre-check
    // -------------------------------------------------------------------------

    /// <summary>
    /// O(n) walk that returns actionable errors for all well-known structural violations
    /// without invoking JSON-Schema evaluation.  Returns an empty list when the theme
    /// is structurally clean enough to proceed to full schema evaluation.
    /// </summary>
    private static List<ThemeValidationError> FastStructuralCheck(JsonNode root)
    {
        var errors = new List<ThemeValidationError>();

        if (root is not JsonObject rootObj)
        {
            errors.Add(new ThemeValidationError("/", "type", "Theme root must be a JSON object.", "", null));
            return errors;
        }

        // 1. Top-level unknown keys
        foreach (var key in rootObj.Select(kvp => kvp.Key))
        {
            if (!AllowedTopLevelKeys.Contains(key))
            {
                errors.Add(new ThemeValidationError(
                    $"/{key}",
                    "additionalProperties",
                    $"'{key}' is not a recognised top-level theme property.",
                    "",
                    $"Allowed top-level keys include: name, dataColors, textClasses, visualStyles, foreground, background, good, neutral, bad, maximum, center, minimum, tableAccent, etc. Remove or rename '{key}'."));
            }
        }

        // 2. textClasses: only allowed class names
        if (rootObj.TryGetPropertyValue("textClasses", out var textClassesNode) &&
            textClassesNode is JsonObject textClasses)
        {
            foreach (var key in textClasses.Select(kvp => kvp.Key))
            {
                if (!AllowedTextClasses.Contains(key))
                {
                    errors.Add(new ThemeValidationError(
                        $"/textClasses/{key}",
                        "additionalProperties",
                        $"'{key}' is not a recognised textClasses entry.",
                        "",
                        $"Allowed textClasses keys: {string.Join(", ", AllowedTextClasses)}."));
                }
            }
        }

        // 3. visualStyles: wildcard '*' key and unknown visual type names
        if (rootObj.TryGetPropertyValue("visualStyles", out var visualStylesNode) &&
            visualStylesNode is JsonObject visualStyles)
        {
            foreach (var vsKey in visualStyles.Select(kvp => kvp.Key))
            {
                if (vsKey == "*")
                {
                    errors.Add(new ThemeValidationError(
                        "/visualStyles/*",
                        "additionalProperties",
                        "'*' is not a valid visualStyles key.",
                        "",
                        $"'*' global overrides are not supported by the schema. Move your overrides under individual visual type keys such as: {string.Join(", ", AllowedVisualStyles.Take(8))}, ... Use the exact names defined in the schema."));
                }
                else if (!AllowedVisualStyles.Contains(vsKey))
                {
                    errors.Add(new ThemeValidationError(
                        $"/visualStyles/{vsKey}",
                        "additionalProperties",
                        $"'{vsKey}' is not a recognised visual type in visualStyles.",
                        "",
                        $"Known visual types: {string.Join(", ", AllowedVisualStyles.Take(10))}, ..."));
                }
            }
        }

        // 4. Banned properties anywhere in the document (recursive walk)
        WalkForBannedProperties(root, "/", errors);

        return errors;
    }

    private static void WalkForBannedProperties(JsonNode node, string path, List<ThemeValidationError> errors)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, child) in obj)
                {
                    if (BannedPropertyHints.TryGetValue(key, out var hint))
                    {
                        errors.Add(new ThemeValidationError(
                            $"{path.TrimEnd('/')}/{key}",
                            "additionalProperties",
                            $"'{key}' is not a valid Power BI theme property.",
                            "",
                            hint));
                    }
                    if (child is not null)
                        WalkForBannedProperties(child, $"{path.TrimEnd('/')}/{key}", errors);
                }
                break;

            case JsonArray arr:
                for (var i = 0; i < arr.Count; i++)
                    if (arr[i] is not null)
                        WalkForBannedProperties(arr[i]!, $"{path.TrimEnd('/')}/{i}", errors);
                break;
        }
    }

    // -------------------------------------------------------------------------
    // Schema-evaluation helpers (used after fast-check passes)
    // -------------------------------------------------------------------------

    private static void CollectInvalidLeaves(EvaluationResults current, List<EvaluationResults> leaves)
    {
        if (current.IsValid)
            return;

        var children = current.Details?.Where(d => !d.IsValid).ToList() ?? new List<EvaluationResults>();
        if (children.Count == 0)
        {
            leaves.Add(current);
            return;
        }

        foreach (var child in children)
            CollectInvalidLeaves(child, leaves);
    }

    private static string ReadKeyword(EvaluationResults node)
    {
        var evaluationPath = ReadPropertyAsString(node, "EvaluationPath");
        if (string.IsNullOrWhiteSpace(evaluationPath))
            return "validation";

        var trimmed = evaluationPath.TrimEnd('/');
        var idx = trimmed.LastIndexOf('/');
        if (idx < 0)
            return trimmed;

        var keyword = trimmed[(idx + 1)..];
        return string.IsNullOrWhiteSpace(keyword) ? "validation" : keyword;
    }

    private static string ReadMessage(EvaluationResults node)
    {
        var errorsProp = typeof(EvaluationResults).GetProperty("Errors");
        if (errorsProp?.GetValue(node) is IEnumerable<KeyValuePair<string, string>> stringErrors)
        {
            var first = stringErrors.FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(first.Value))
                return first.Value;
        }

        if (errorsProp?.GetValue(node) is IEnumerable<KeyValuePair<string, object>> objectErrors)
        {
            var first = objectErrors.FirstOrDefault();
            if (first.Value != null)
                return first.Value.ToString() ?? NoDetailAvailableMessage;
        }

        return NoDetailAvailableMessage;
    }

    private static string ReadPropertyAsString(object obj, string propertyName)
    {
        var value = obj.GetType().GetProperty(propertyName)?.GetValue(obj);
        return value?.ToString() ?? string.Empty;
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "/";

        return path.StartsWith('/') ? path : $"/{path}";
    }

    private static string? BuildSchemaHint(string path, string keyword, string message, JsonNode rootNode)
    {
        var messageLower = message.ToLowerInvariant();
        var pathLower = path.ToLowerInvariant();

        if (keyword.Contains("pattern", StringComparison.OrdinalIgnoreCase) && messageLower.Contains("#"))
            return "Use hex colors in one of these formats: #RGB, #RRGGBB, or #AARRGGBB.";

        if (path == "/" && keyword.Contains("additionalProperties", StringComparison.OrdinalIgnoreCase))
            return "Top-level theme properties are strict. Keep only schema-approved keys such as name, dataColors, textClasses, visualStyles, and semantic colors.";

        if (pathLower.Contains("/visualstyles/page") && messageLower.Contains("wallpaper"))
            return "Remove 'wallpaper' from page visual style. Use only schema-defined page properties (for example backgroundColor, image, transparency).";

        return null;
    }
}
