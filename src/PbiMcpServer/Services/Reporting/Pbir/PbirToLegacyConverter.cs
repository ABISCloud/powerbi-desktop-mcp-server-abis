using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace PbiMcpServer.Services.Reporting.Pbir;

public sealed class PbirConversionStats
{
    public int Pages { get; internal set; }
    public int Visuals { get; internal set; }
    public int Groups { get; internal set; }
    public int VisualsWithQuery { get; internal set; }

    /// <summary>Distinct table.field references bound by visual queries.</summary>
    public int DistinctFieldRefs { get; internal set; }
}

public sealed record PbirConversionResult(JsonObject Report, PbirConversionStats Stats, IReadOnlyList<string> Warnings);

/// <summary>
/// Converts a PBIR report (one folder per page, one per visual) into the single-file report.json layout
/// that the report tools read. Reads only; never writes. The result is for analysis and is not meant to
/// be opened in Power BI Desktop.
///
/// The mapping is the same as in ABIS Desktop (packages/powerbi-analysis/src/pbir/pbir-to-legacy.ts), and
/// the conformance test compares both results. Change both together, or graphs and tools disagree about
/// the same report. What a reader may not expect:
///  - pages and visuals are ordered by name, as Desktop does in report.json; "ordinal" is the page order;
///  - a queryRef stays exactly as stored, even when it is an old alias. The real table and column are in
///    prototypeQuery;
///  - visualGroup, parentGroupName and isHidden are at the top level of visual.json, and a group has no
///    "visual" at all.
/// </summary>
public sealed class PbirToLegacyConverter
{
    private static readonly Dictionary<string, int> DisplayOptions = new() { ["FitToPage"] = 1, ["FitToWidth"] = 2, ["ActualSize"] = 3 };
    private static readonly Dictionary<string, int> InteractionTypes = new() { ["DataFilter"] = 1 };
    private static readonly Dictionary<string, int> GroupModes = new() { ["ScaleMode"] = 0, ["ScrollMode"] = 1 };
    private static readonly Dictionary<string, int> FilterOrigins = new() { ["Auto"] = 0, ["User"] = 1 };
    private static readonly Dictionary<string, int> ExportDataModes = new() { ["AllowSummarized"] = 1 };
    private static readonly Dictionary<string, int> PackageTypes = new() { ["SharedResources"] = 2, ["RegisteredResources"] = 1 };
    private static readonly Dictionary<string, int> PackageItemTypes = new() { ["BaseTheme"] = 202, ["CustomTheme"] = 201, ["Image"] = 100 };

    private static readonly Regex AggregatedRef = new(@"^[A-Za-z]+\(", RegexOptions.CultureInvariant);

    private readonly string _root;
    private readonly PbirConversionStats _stats = new();
    private readonly List<string> _warnings = new();
    private readonly HashSet<string> _fieldRefs = new(StringComparer.Ordinal);

    private PbirToLegacyConverter(string root) => _root = root;

    /// <param name="reportRoot">The &lt;Name&gt;.Report folder.</param>
    /// <exception cref="ReportSourceException">The definition is incomplete, has no pages, or holds a file that is not valid JSON.</exception>
    public static PbirConversionResult Convert(string reportRoot, CancellationToken cancellationToken = default)
        => new PbirToLegacyConverter(reportRoot).Convert(cancellationToken);

    private PbirConversionResult Convert(CancellationToken cancellationToken)
    {
        var definition = Path.Combine(_root, "definition");
        var pagesFolder = Path.Combine(definition, "pages");
        var pagesFile = Path.Combine(pagesFolder, "pages.json");
        if (!File.Exists(pagesFile))
        {
            throw new ReportSourceException(
                ReportSourceException.PbirIncomplete,
                $"The report is in the PBIR format, but this file is missing: {pagesFile}");
        }

        var reportFile = Path.Combine(definition, "report.json");
        var reportMeta = File.Exists(reportFile) ? Read(reportFile) : new JsonObject();
        if (!File.Exists(reportFile)) _warnings.Add("definition/report.json is missing; report-level settings are empty.");
        WarnAboutPartsLeftOut(definition);

        var pagesMeta = Read(pagesFile);
        var pageOrder = (pagesMeta["pageOrder"] as JsonArray)?.Select(AsString).OfType<string>().ToList() ?? new List<string>();
        var folders = Directory.GetDirectories(pagesFolder).Select(folder => Path.GetFileName(folder)!).ToList();
        var unlisted = folders.Except(pageOrder, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();

        foreach (var name in pageOrder.Except(folders, StringComparer.Ordinal))
            _warnings.Add($"Page '{name}' is listed in pages.json but has no folder.");
        foreach (var name in unlisted)
            _warnings.Add($"Page folder '{name}' is not listed in pages.json pageOrder; appended at the end.");

        var ordered = pageOrder.Where(folders.Contains).Concat(unlisted).ToList();
        var sections = new JsonArray();
        foreach (var name in ordered.Order(StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var folder = Path.Combine(pagesFolder, name);
            var pageFile = Path.Combine(folder, "page.json");
            if (!File.Exists(pageFile))
            {
                _warnings.Add($"Page folder '{name}' has no page.json; skipped.");
                continue;
            }

            sections.Add((JsonNode)ConvertPage(Read(pageFile), folder, ordered.IndexOf(name)));
        }

        if (sections.Count == 0)
        {
            throw new ReportSourceException(ReportSourceException.PbirEmpty, $"The report has no pages: {pagesFolder}");
        }

        _stats.Pages = sections.Count;
        _stats.DistinctFieldRefs = _fieldRefs.Count;

        var report = new JsonObject
        {
            ["config"] = PbirJson.ToCompactString(ReportConfig(reportMeta, ordered, AsString(pagesMeta["activePageName"]))),
            ["filters"] = PbirJson.ToCompactString(ConvertFilters(reportMeta["filterConfig"])),
            ["layoutOptimization"] = 0,
            ["publicCustomVisuals"] = (reportMeta["publicCustomVisuals"] as JsonArray)?.DeepClone() ?? new JsonArray(),
            ["resourcePackages"] = ConvertResourcePackages(reportMeta["resourcePackages"] as JsonArray),
            ["sections"] = sections
        };
        if (AsString(Get(reportMeta, "themeCollection", "customTheme", "name")) is { } theme) report["theme"] = theme;

        return new PbirConversionResult(SortKeys(report), _stats, _warnings);
    }

    /// <summary>What a reader of the result would miss without being told.</summary>
    private void WarnAboutPartsLeftOut(string definition)
    {
        var bookmarks = Path.Combine(definition, "bookmarks");
        if (Directory.Exists(bookmarks) && Directory.EnumerateFiles(bookmarks, "*.bookmark.json").Count() is var count and > 0)
            _warnings.Add($"{count} bookmark(s) are not part of the result.");
        if (File.Exists(Path.Combine(definition, "reportExtensions.json")))
            _warnings.Add("Measures defined in the report itself (definition/reportExtensions.json) are not part of the result. Visuals that use them still list them.");
    }

    // ── Pages ────────────────────────────────────────────────────────────────

    private JsonObject ConvertPage(JsonObject page, string folder, int ordinal)
    {
        var name = AsString(page["name"]) ?? Path.GetFileName(folder);
        var visuals = new List<(string Name, JsonObject Visual, JsonObject? Mobile)>();
        var visualsFolder = Path.Combine(folder, "visuals");
        if (Directory.Exists(visualsFolder))
        {
            foreach (var visualFolder in Directory.GetDirectories(visualsFolder))
            {
                var visualFile = Path.Combine(visualFolder, "visual.json");
                if (!File.Exists(visualFile))
                {
                    _warnings.Add($"Visual folder '{name}/visuals/{Path.GetFileName(visualFolder)}' has no visual.json; skipped.");
                    continue;
                }

                var visual = Read(visualFile);
                var mobileFile = Path.Combine(visualFolder, "mobile.json");
                visuals.Add((
                    AsString(visual["name"]) ?? Path.GetFileName(visualFolder),
                    visual,
                    File.Exists(mobileFile) ? Read(mobileFile) : null));
            }
        }

        var containers = new JsonArray();
        foreach (var (visualName, visual, mobile) in visuals.OrderBy(v => v.Name, StringComparer.Ordinal))
            containers.Add((JsonNode)ConvertVisual(name, visualName, visual, mobile));

        var config = new JsonObject();
        if (page["visualInteractions"] is JsonArray interactions)
        {
            var relationships = new JsonArray();
            foreach (var interaction in interactions.OfType<JsonObject>())
            {
                var copy = (JsonObject)interaction.DeepClone();
                if (copy.ContainsKey("type")) copy["type"] = MapEnum(InteractionTypes, interaction["type"]);
                relationships.Add((JsonNode)copy);
            }
            config["relationships"] = relationships;
        }
        CopyIfPresent(page, "objects", config);
        if (AsString(page["visibility"]) == "HiddenInViewMode") config["visibility"] = 1;
        CopyIfPresent(page, "pageBinding", config);
        CopyIfPresent(page, "type", config);
        if (page["filterConfig"] is JsonObject filterConfig) CopyIfPresent(filterConfig, "filterSortOrder", config);

        var section = new JsonObject
        {
            ["config"] = PbirJson.ToCompactString(config),
            ["displayName"] = AsString(page["displayName"]) ?? name,
            ["displayOption"] = DisplayOptions.GetValueOrDefault(AsString(page["displayOption"]) ?? string.Empty, 1),
            ["filters"] = PbirJson.ToCompactString(ConvertFilters(page["filterConfig"])),
            ["height"] = AsNumber(page["height"]) ?? 720,
            ["name"] = name,
            ["visualContainers"] = containers,
            ["width"] = AsNumber(page["width"]) ?? 1280
        };
        if (ordinal > 0) section["ordinal"] = ordinal;
        CopyIfPresent(page, "verticalAlignment", section);
        return SortKeys(section);
    }

    // ── Visuals ──────────────────────────────────────────────────────────────

    private JsonObject ConvertVisual(string pageName, string name, JsonObject source, JsonObject? mobile)
    {
        _stats.Visuals++;
        var position = source["position"] as JsonObject ?? new JsonObject();
        var layouts = new JsonArray { new JsonObject { ["id"] = 0, ["position"] = LayoutPosition(position) } };
        if (mobile?["position"] is JsonObject mobilePosition)
            layouts.Add((JsonNode)new JsonObject { ["id"] = 1, ["position"] = LayoutPosition(mobilePosition) });

        var config = new JsonObject { ["name"] = name, ["layouts"] = layouts };
        var visual = source["visual"] as JsonObject;
        var group = source["visualGroup"] as JsonObject;
        var isHidden = AsBool(source["isHidden"]);

        if (group != null)
        {
            _stats.Groups++;
            config["singleVisualGroup"] = ConvertGroup(pageName, name, group, isHidden);
        }
        else if (visual != null)
        {
            config["singleVisual"] = ConvertSingleVisual(visual, isHidden);
        }
        else
        {
            _warnings.Add($"Visual '{pageName}/{name}' has neither 'visual' nor 'visualGroup'; kept with position only.");
        }

        if ((AsString(source["parentGroupName"]) ?? AsString(visual?["parentGroupName"])) is { } parent) config["parentGroupName"] = parent;
        CopyIfPresent(source, "howCreated", config);

        // Desktop rounds these to two decimals; config.layouts keeps the full precision.
        var container = new JsonObject
        {
            ["config"] = PbirJson.ToCompactString(config),
            ["height"] = Round(position["height"]),
            ["width"] = Round(position["width"]),
            ["x"] = Round(position["x"]),
            ["y"] = Round(position["y"]),
            ["z"] = Round(position["z"])
        };
        var filterConfig = source["filterConfig"] ?? visual?["filterConfig"];
        if (group == null || filterConfig != null) container["filters"] = PbirJson.ToCompactString(ConvertFilters(filterConfig));
        return SortKeys(container);
    }

    private JsonObject ConvertGroup(string pageName, string name, JsonObject group, bool isHidden)
    {
        var mode = MapEnum(GroupModes, group["groupMode"]);
        if (AsString(mode) is { } unknown)
            _warnings.Add($"Visual group '{pageName}/{name}' has unknown groupMode '{unknown}'; kept as is.");

        var result = new JsonObject { ["displayName"] = AsString(group["displayName"]) ?? name, ["groupMode"] = mode ?? 0 };
        foreach (var (key, value) in group)
        {
            if (key is not ("displayName" or "groupMode")) result[key] = value?.DeepClone();
        }
        if (isHidden) result["isHidden"] = true;
        return result;
    }

    private JsonObject ConvertSingleVisual(JsonObject visual, bool isHidden)
    {
        var result = new JsonObject { ["visualType"] = AsString(visual["visualType"]) ?? string.Empty };
        var query = visual["query"] as JsonObject;
        var roles = (query?["queryState"] as JsonObject)?
            .Where(role => role.Value is JsonObject)
            .Select(role => (Name: role.Key, State: (JsonObject)role.Value!))
            .ToList() ?? new();

        var aliases = QueryAliases(roles.SelectMany(role => Projections(role.State)).Select(projection => projection["field"]));
        var projections = new JsonObject();
        var select = new JsonArray();
        var columnProperties = new JsonObject();
        var fieldParameters = new JsonObject();

        foreach (var (role, state) in roles)
        {
            var roleProjections = new JsonArray();
            foreach (var projection in Projections(state))
            {
                var field = projection["field"];
                var fieldRef = FieldRef(field);
                var queryRef = AsString(projection["queryRef"]) ?? fieldRef ?? string.Empty;
                if (fieldRef != null) _fieldRefs.Add(fieldRef);

                var entry = new JsonObject { ["queryRef"] = queryRef };
                if (AsBool(projection["active"])) entry["active"] = true;
                roleProjections.Add((JsonNode)entry);

                if (AsString(projection["displayName"]) is { } displayName)
                    columnProperties[ColumnPropertiesKey(queryRef, field)] = new JsonObject { ["displayName"] = displayName };

                var selectItem = WithAliases(field, aliases) as JsonObject ?? new JsonObject();
                selectItem["Name"] = queryRef;
                if (AsString(projection["nativeQueryRef"]) is { } nativeRef) selectItem["NativeReferenceName"] = nativeRef;
                select.Add((JsonNode)selectItem);
            }

            if (roleProjections.Count > 0) projections[role] = roleProjections;
            if (state["fieldParameters"] is JsonArray { Count: > 0 } parameters) fieldParameters[role] = ConvertFieldParameters(parameters);
        }

        if (projections.Count > 0)
        {
            _stats.VisualsWithQuery++;
            result["projections"] = projections;
            result["prototypeQuery"] = PrototypeQuery(aliases, select, Get(query, "sortDefinition", "sort") as JsonArray);
        }
        if (fieldParameters.Count > 0) result["queryFieldParametersByRole"] = fieldParameters;

        CopyIfPresent(visual, "drillFilterOtherVisuals", result);
        if (AsBool(Get(query, "sortDefinition", "isDefaultSort"))) result["hasDefaultSort"] = true;
        CopyIfPresent(visual, "syncGroup", result);
        CopyIfPresent(visual, "expansionStates", result);
        if (!CopyIfPresent(visual, "columnProperties", result) && columnProperties.Count > 0) result["columnProperties"] = columnProperties;
        CopyIfPresent(visual, "objects", result);
        CopyIfPresent(visual, "visualContainerObjects", result, "vcObjects");
        if (isHidden) result["display"] = new JsonObject { ["mode"] = "hidden" };
        return result;
    }

    private static IEnumerable<JsonObject> Projections(JsonObject roleState)
        => (roleState["projections"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>();

    private static JsonObject PrototypeQuery(List<(string Entity, string Alias)> aliases, JsonArray select, JsonArray? sort)
    {
        var from = new JsonArray();
        foreach (var (entity, alias) in aliases)
            from.Add((JsonNode)new JsonObject { ["Name"] = alias, ["Entity"] = entity, ["Type"] = 0 });

        var query = new JsonObject { ["Version"] = 2, ["From"] = from, ["Select"] = select };
        if (sort is { Count: > 0 })
        {
            var orderBy = new JsonArray();
            foreach (var item in sort.OfType<JsonObject>())
            {
                orderBy.Add((JsonNode)new JsonObject
                {
                    ["Direction"] = AsString(item["direction"]) == "Ascending" ? 1 : 2,
                    ["Expression"] = WithAliases(item["field"], aliases) ?? new JsonObject()
                });
            }
            query["OrderBy"] = orderBy;
        }
        return query;
    }

    private static JsonArray ConvertFieldParameters(JsonArray parameters)
    {
        var result = new JsonArray();
        foreach (var parameter in parameters.OfType<JsonObject>())
        {
            var item = new JsonObject();
            CopyIfPresent(parameter, "index", item);
            CopyIfPresent(parameter, "length", item);
            if (!CopyIfPresent(parameter, "parameterExpr", item, "expr")) CopyIfPresent(parameter, "expr", item);
            foreach (var (key, value) in parameter)
            {
                if (key is not ("index" or "length" or "parameterExpr" or "expr")) item[key] = value?.DeepClone();
            }
            result.Add((JsonNode)item);
        }
        return result;
    }

    // ── Field references ─────────────────────────────────────────────────────

    /// <summary>Table names in order of first use, each with its query alias: first letter, then s1, s2, …</summary>
    private static List<(string Entity, string Alias)> QueryAliases(IEnumerable<JsonNode?> fields)
    {
        var entities = new List<string>();
        foreach (var field in fields) CollectEntities(field, entities);

        var result = new List<(string, string)>();
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entity in entities)
        {
            var first = entity.Length > 0 ? char.ToLowerInvariant(entity[0]) : 'e';
            var letter = char.IsAsciiLetterLower(first) ? first.ToString() : "e";
            var alias = letter;
            for (var i = 1; !used.Add(alias); i++) alias = letter + i;
            result.Add((entity, alias));
        }
        return result;
    }

    private static void CollectEntities(JsonNode? node, List<string> entities)
    {
        if (node is JsonArray array)
        {
            foreach (var item in array) CollectEntities(item, entities);
        }
        else if (node is JsonObject obj)
        {
            foreach (var (key, value) in obj)
            {
                if (key == "SourceRef" && AsString(Get(value, "Entity")) is { } entity && !entities.Contains(entity)) entities.Add(entity);
                CollectEntities(value, entities);
            }
        }
    }

    /// <summary>A copy in which each SourceRef names the query alias instead of the table.</summary>
    private static JsonNode? WithAliases(JsonNode? node, List<(string Entity, string Alias)> aliases)
    {
        switch (node)
        {
            case JsonArray array:
                return new JsonArray(array.Select(item => WithAliases(item, aliases)).ToArray());
            case JsonObject obj:
                var result = new JsonObject();
                foreach (var (key, value) in obj)
                {
                    var alias = key == "SourceRef" && AsString(Get(value, "Entity")) is { } entity
                        ? aliases.FirstOrDefault(a => a.Entity == entity).Alias
                        : null;
                    result[key] = alias != null ? new JsonObject { ["Source"] = alias } : WithAliases(value, aliases);
                }
                return result;
            default:
                return node?.DeepClone();
        }
    }

    /// <summary>
    /// The table.field a field expression is bound to, looking through an aggregation or a date-hierarchy
    /// level. Null for expressions without a single field, such as arithmetic.
    /// </summary>
    internal static string? FieldRef(JsonNode? field)
    {
        foreach (var kind in new[] { "Column", "Measure" })
        {
            if (AsString(Get(field, kind, "Property")) is { } property &&
                AsString(Get(field, kind, "Expression", "SourceRef", "Entity")) is { } entity)
            {
                return $"{entity}.{property}";
            }
        }

        if (Get(field, "Aggregation") != null) return FieldRef(Get(field, "Aggregation", "Expression"));

        var variation = DateHierarchySource(field);
        return AsString(Get(variation, "Expression", "SourceRef", "Entity")) is { } table && AsString(Get(variation, "Property")) is { } column
            ? $"{table}.{column}"
            : null;
    }

    private static string? FieldProperty(JsonNode? field)
        => AsString(Get(field, "Column", "Property"))
           ?? AsString(Get(field, "Measure", "Property"))
           ?? (Get(field, "Aggregation") != null
               ? FieldProperty(Get(field, "Aggregation", "Expression"))
               : AsString(Get(DateHierarchySource(field), "Property")));

    private static JsonNode? DateHierarchySource(JsonNode? field)
        => Get(field, "HierarchyLevel", "Expression", "Hierarchy", "Expression", "PropertyVariationSource");

    /// <summary>
    /// Desktop keys a renamed field by the table part of its queryRef plus the real column name
    /// ("Sales.Rgn" bound to Region gives "Sales.Region"). Aggregated references keep the queryRef.
    /// </summary>
    private static string ColumnPropertiesKey(string queryRef, JsonNode? field)
    {
        var dot = queryRef.IndexOf('.');
        return dot > 0 && !AggregatedRef.IsMatch(queryRef) && FieldProperty(field) is { } property
            ? $"{queryRef[..dot]}.{property}"
            : queryRef;
    }

    // ── Filters, report settings, resources ──────────────────────────────────

    /// <summary>"field" is called "expression" in report.json.</summary>
    private static JsonArray ConvertFilters(JsonNode? filterConfig)
    {
        var result = new JsonArray();
        foreach (var filter in (filterConfig as JsonArray ?? Get(filterConfig, "filters") as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
        {
            var item = new JsonObject();
            foreach (var (key, value) in filter)
            {
                if (key == "field") item["expression"] = value?.DeepClone();
                else if (key == "howCreated") item[key] = MapEnum(FilterOrigins, value);
                else item[key] = value?.DeepClone();
            }
            result.Add((JsonNode)item);
        }
        return result;
    }

    private static JsonObject ReportConfig(JsonObject reportMeta, List<string> pageOrder, string? activePage)
    {
        var themes = new JsonObject();
        foreach (var key in new[] { "baseTheme", "customTheme" })
        {
            if (Get(reportMeta, "themeCollection", key) is not JsonObject theme) continue;
            var item = new JsonObject();
            CopyIfPresent(theme, "name", item);
            CopyIfPresent(theme, "reportVersionAtImport", item, "version");
            if (theme.ContainsKey("type")) item["type"] = MapEnum(PackageTypes, theme["type"]);
            themes[key] = item;
        }

        var config = new JsonObject
        {
            ["version"] = "5.67",
            ["themeCollection"] = themes,
            ["activeSectionIndex"] = activePage == null ? 0 : Math.Max(0, pageOrder.IndexOf(activePage))
        };

        var settings = (reportMeta["settings"] as JsonObject)?.DeepClone() as JsonObject;
        if (settings != null)
        {
            // report.json keeps this one next to the settings, not among them.
            if (CopyIfPresent(settings, "defaultDrillFilterOtherVisuals", config)) settings.Remove("defaultDrillFilterOtherVisuals");
            if (settings.ContainsKey("exportDataMode")) settings["exportDataMode"] = MapEnum(ExportDataModes, settings["exportDataMode"]);
        }
        CopyIfPresent(reportMeta, "slowDataSourceSettings", config);
        if (settings != null) config["settings"] = settings;
        CopyIfPresent(reportMeta, "objects", config);
        return config;
    }

    private static JsonArray ConvertResourcePackages(JsonArray? packages)
    {
        var result = new JsonArray();
        foreach (var package in packages?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
        {
            var items = new JsonArray();
            foreach (var source in (package["items"] as JsonArray)?.OfType<JsonObject>() ?? Enumerable.Empty<JsonObject>())
            {
                var item = new JsonObject();
                CopyIfPresent(source, "name", item);
                CopyIfPresent(source, "path", item);
                item["type"] = MapToNumber(PackageItemTypes, source["type"], fallback: 0);
                items.Add((JsonNode)item);
            }

            var converted = new JsonObject { ["disabled"] = false, ["items"] = items };
            CopyIfPresent(package, "name", converted);
            converted["type"] = MapToNumber(PackageTypes, package["type"], fallback: 2);
            result.Add((JsonNode)new JsonObject { ["resourcePackage"] = converted });
        }
        return result;
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    /// <summary>Reads one definition file. A broken file stops the conversion and is named; it is never skipped.</summary>
    private JsonObject Read(string file)
    {
        try
        {
            return PbirJson.Parse(File.ReadAllText(file)) as JsonObject ?? new JsonObject();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            throw new ReportSourceException(
                ReportSourceException.PbirInvalidJson, $"{Path.GetRelativePath(_root, file)}: {ex.Message}", ex);
        }
    }

    private static JsonNode? Get(JsonNode? node, params string[] path)
    {
        foreach (var key in path)
        {
            if (node is not JsonObject obj) return null;
            node = obj[key];
        }
        return node;
    }

    private static bool CopyIfPresent(JsonObject source, string key, JsonObject target, string? targetKey = null)
    {
        if (!source.TryGetPropertyValue(key, out var value)) return false;
        target[targetKey ?? key] = value?.DeepClone();
        return true;
    }

    private static string? AsString(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static double? AsNumber(JsonNode? node) => node is JsonValue value && value.TryGetValue<double>(out var number) ? number : null;

    private static bool AsBool(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    /// <summary>The number report.json uses for a named value. A name we do not know is kept as text.</summary>
    private static JsonNode? MapEnum(Dictionary<string, int> map, JsonNode? value)
        => AsString(value) is { } name && map.TryGetValue(name, out var number) ? JsonValue.Create(number) : value?.DeepClone();

    /// <summary>As MapEnum, but for places where report.json always has a number.</summary>
    private static JsonNode MapToNumber(Dictionary<string, int> map, JsonNode? value, int fallback)
        => AsNumber(value) != null ? value!.DeepClone() : map.GetValueOrDefault(AsString(value) ?? string.Empty, fallback);

    private static double Round(JsonNode? value) => Math.Floor((AsNumber(value) ?? 0) * 100 + 0.5) / 100;

    private static JsonObject LayoutPosition(JsonObject position)
    {
        var result = new JsonObject();
        foreach (var key in new[] { "x", "y", "z", "width", "height" }) result[key] = position[key]?.DeepClone() ?? 0;
        CopyIfPresent(position, "tabOrder", result);
        CopyIfPresent(position, "angle", result);
        return result;
    }

    private static JsonObject SortKeys(JsonObject source)
    {
        var sorted = new JsonObject();
        foreach (var (key, value) in source.OrderBy(property => property.Key, StringComparer.Ordinal).ToList())
        {
            source.Remove(key);
            sorted[key] = value;
        }
        return sorted;
    }
}
