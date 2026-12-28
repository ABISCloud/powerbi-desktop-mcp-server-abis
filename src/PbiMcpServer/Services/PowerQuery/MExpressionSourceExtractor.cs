using System.Text.RegularExpressions;
using PbiMcpServer.Contracts;

namespace PbiMcpServer.Services.PowerQuery;

public class MExpressionSourceExtractor
{
    private static readonly Regex DatabricksNavigationPattern = new(
        @"\{?\[Name\s*=\s*""([^""]+)""\s*,\s*Kind\s*=\s*""(View|Table)""\s*\]\}?\[Data\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex UnityCatalogPattern = new(
        @"\b([A-Za-z_]\w*)\.([A-Za-z_]\w*)\.([A-Za-z_]\w*)\b",
        RegexOptions.Compiled);

    private static readonly Regex SqlNavigationPattern = new(
        @"\{?\[Schema\s*=\s*""([^""]+)""\s*,\s*Item\s*=\s*""([^""]+)""\s*\]\}?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SchemaVariablePattern = new(
        @"\b([A-Za-z_]\w*)_Schema\s*=",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex GenericNavigationPattern = new(
        @"\bSource\s*\{?\[Name\s*=\s*""([^""]+)""\s*\]\}?",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Matches Excel.Workbook(File.Contents(<pathArg>), ...) where <pathArg> is either a quoted literal
    // path or an identifier (resolved separately via ExcelPathVariablePattern). The previous version of
    // this pattern (`Excel\.Workbook\([^)]+,\s*"([^"]+)"`) assumed no nested parentheses before the next
    // comma, which never matches the extremely common File.Contents(...)-wrapped shape Power Query
    // Desktop actually generates -- the inner ")" from File.Contents(...) always broke the `[^)]+` class.
    private static readonly Regex ExcelWorkbookPattern = new(
        @"Excel\.Workbook\s*\(\s*File\.Contents\s*\(\s*(?:""(?<literalPath>[^""]+)""|(?<pathVar>[A-Za-z_]\w*))\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Resolves a path variable assigned earlier in the same `let` block, e.g. `Path = "C:\...\file.xlsx"`.
    private static readonly Regex ExcelPathVariablePattern = new(
        @"\b(?<varName>[A-Za-z_]\w*)\s*=\s*""(?<value>[^""]+\.(?:xlsx|xlsm|xlsb|xls))""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Matches the standard Excel sheet/table/named-range navigation record Power Query emits after
    // Excel.Workbook(...), e.g. `Source{[Item="Sheet1",Kind="Sheet"]}[Data]`. `Item` is only a literal
    // when the sheet name is hardcoded; parameterized sheet selection (a variable in place of the quoted
    // string) is intentionally not matched here -- there is no way to resolve it without evaluating M.
    private static readonly Regex ExcelSheetNavigationPattern = new(
        @"\{?\[Item\s*=\s*""(?<item>[^""]+)""\s*,\s*Kind\s*=\s*""(?<kind>Sheet|Table|DefinedName)""\s*\]\}?\s*\[Data\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex WebContentsPattern = new(
        @"Web\.Contents\(\s*""([^""]+)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ODataFeedPattern = new(
        @"OData\.Feed\(\s*""([^""]+)""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex SqlDatabasePattern = new(
        @"Sql\.Database\(\s*""([^""]+)""\s*,\s*""([^""]+)""\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Matches: ParameterName & "filename.ext"  or  SomeVar & "filename.ext"
    // Common in parameterized models where the file path is built at runtime.
    private static readonly Regex ParameterConcatPattern = new(
        @"[A-Za-z_]\w*\s*&\s*""([^""]+\.[A-Za-z]{2,5})""",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex RenameColumnsPattern = new(
        @"Table\.RenameColumns\([^,]+,\s*\{(?<pairs>.*?)\}\s*\)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);

    private static readonly Regex RenamePairPattern = new(
        @"\{\s*""([^""]+)""\s*,\s*""([^""]+)""\s*\}",
        RegexOptions.Compiled);

    public ExtractedSourcesResult ExtractAllSources(
        string mExpression,
        bool includeSnippet,
        bool includeColumnMappings)
    {
        if (string.IsNullOrWhiteSpace(mExpression))
        {
            return new ExtractedSourcesResult();
        }

        var result = new ExtractedSourcesResult();
        var schemaCandidates = ExtractSchemaCandidates(mExpression);
        var sourceType = DetectSourceType(mExpression);

        ExtractDatabricksSources(mExpression, schemaCandidates, sourceType, includeSnippet, result);
        ExtractSqlSources(mExpression, sourceType, includeSnippet, result);
        ExtractUnityCatalogSources(mExpression, includeSnippet, result);
        ExtractParameterConcatSources(mExpression, includeSnippet, result);
        ExtractGenericSources(mExpression, sourceType, includeSnippet, result);
        ExtractFileAndWebSources(mExpression, includeSnippet, result);

        if (includeColumnMappings)
        {
            result.ColumnMappings = ExtractColumnMappings(mExpression);
        }

        if (schemaCandidates.Count > 1 && !result.ParseWarnings.Contains("multiple_schema_candidates"))
        {
            result.ParseWarnings.Add("multiple_schema_candidates");
        }

        if (result.Sources.Count == 0)
        {
            result.ParseWarnings.Add("no_sources_detected");
        }

        return result;
    }

    public string DetectSourceType(string mExpression)
    {
        if (mExpression.Contains("Databricks.", StringComparison.OrdinalIgnoreCase))
            return "Databricks";
        if (mExpression.Contains("Sql.Database", StringComparison.OrdinalIgnoreCase))
            return "SqlServer";
        if (mExpression.Contains("Excel.Workbook", StringComparison.OrdinalIgnoreCase))
            return "Excel";
        if (mExpression.Contains("Web.Contents", StringComparison.OrdinalIgnoreCase))
            return "Web";
        if (mExpression.Contains("OData.Feed", StringComparison.OrdinalIgnoreCase))
            return "OData";
        if (mExpression.Contains("Odbc.", StringComparison.OrdinalIgnoreCase))
            return "ODBC";
        if (mExpression.Contains("Oracle.", StringComparison.OrdinalIgnoreCase))
            return "Oracle";
        if (mExpression.Contains("Snowflake.", StringComparison.OrdinalIgnoreCase))
            return "Snowflake";
        return "Unknown";
    }

    private static List<string> ExtractSchemaCandidates(string mExpression)
    {
        var candidates = new List<string>();
        foreach (Match match in SchemaVariablePattern.Matches(mExpression))
        {
            var schema = match.Groups[1].Value;
            if (!string.IsNullOrWhiteSpace(schema) && !candidates.Contains(schema, StringComparer.OrdinalIgnoreCase))
            {
                candidates.Add(schema);
            }
        }
        return candidates;
    }

    private static void ExtractDatabricksSources(
        string mExpression,
        List<string> schemaCandidates,
        string sourceType,
        bool includeSnippet,
        ExtractedSourcesResult result)
    {
        foreach (Match match in DatabricksNavigationPattern.Matches(mExpression))
        {
            var table = match.Groups[1].Value;
            if (string.IsNullOrWhiteSpace(table))
                continue;

            var schema = schemaCandidates.FirstOrDefault();
            var warnings = new List<string>();
            var confidence = 1.0;
            var status = "success";

            if (string.IsNullOrWhiteSpace(schema))
            {
                status = "partial";
                confidence = 0.6;
                warnings.Add("schema_not_detected");
            }

            var source = new SourceTableReference
            {
                Name = table,
                Schema = schema,
                SourceType = sourceType == "Unknown" ? "Databricks" : sourceType,
                FullyQualifiedName = BuildFqn(null, schema, table),
                ParseStatus = status,
                ParseConfidence = confidence,
                MExpressionSnippet = includeSnippet ? match.Value : null,
                ParseWarnings = warnings
            };

            AddSource(result, source);
        }
    }

    private static void ExtractSqlSources(
        string mExpression,
        string sourceType,
        bool includeSnippet,
        ExtractedSourcesResult result)
    {
        foreach (Match match in SqlNavigationPattern.Matches(mExpression))
        {
            var schema = match.Groups[1].Value;
            var table = match.Groups[2].Value;
            if (string.IsNullOrWhiteSpace(table))
                continue;

            var source = new SourceTableReference
            {
                Name = table,
                Schema = schema,
                SourceType = sourceType == "Unknown" ? "SqlServer" : sourceType,
                FullyQualifiedName = BuildFqn(null, schema, table),
                ParseStatus = string.IsNullOrWhiteSpace(schema) ? "partial" : "success",
                ParseConfidence = string.IsNullOrWhiteSpace(schema) ? 0.6 : 1.0,
                MExpressionSnippet = includeSnippet ? match.Value : null,
                ParseWarnings = string.IsNullOrWhiteSpace(schema) ? new List<string> { "schema_not_detected" } : new List<string>()
            };

            AddSource(result, source);
        }
    }

    private static void ExtractUnityCatalogSources(
        string mExpression,
        bool includeSnippet,
        ExtractedSourcesResult result)
    {
        foreach (Match match in UnityCatalogPattern.Matches(mExpression))
        {
            var catalog = match.Groups[1].Value;
            var schema = match.Groups[2].Value;
            var table = match.Groups[3].Value;

            if (string.IsNullOrWhiteSpace(table))
                continue;

            var source = new SourceTableReference
            {
                Name = table,
                Schema = schema,
                Catalog = catalog,
                SourceType = "Databricks",
                FullyQualifiedName = BuildFqn(catalog, schema, table),
                ParseStatus = "partial",
                ParseConfidence = 0.5,
                MExpressionSnippet = includeSnippet ? match.Value : null,
                ParseWarnings = new List<string> { "unity_catalog_pattern" }
            };

            AddSource(result, source);
        }
    }

    private static void ExtractParameterConcatSources(
        string mExpression,
        bool includeSnippet,
        ExtractedSourcesResult result)
    {
        foreach (Match match in ParameterConcatPattern.Matches(mExpression))
        {
            var fileName = match.Groups[1].Value;
            if (string.IsNullOrWhiteSpace(fileName))
                continue;

            // Determine source type from extension
            var ext = System.IO.Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
            var sourceType = ext switch
            {
                "xlsx" or "xls" or "xlsm" => "Excel",
                "csv" or "txt" => "FlatFile",
                "json" => "Json",
                "xml" => "Xml",
                _ => "File"
            };

            AddSource(result, new SourceTableReference
            {
                Name = fileName,
                SourceType = sourceType,
                FullyQualifiedName = fileName,
                ParseStatus = "success",
                ParseConfidence = 0.85,
                MExpressionSnippet = includeSnippet ? match.Value : null,
                ParseWarnings = new List<string> { "parameterized_path" }
            });
        }
    }

    private static void ExtractGenericSources(
        string mExpression,
        string sourceType,
        bool includeSnippet,
        ExtractedSourcesResult result)
    {
        foreach (Match match in GenericNavigationPattern.Matches(mExpression))
        {
            var table = match.Groups[1].Value;
            if (string.IsNullOrWhiteSpace(table))
                continue;

            var source = new SourceTableReference
            {
                Name = table,
                SourceType = sourceType,
                FullyQualifiedName = table,
                ParseStatus = "partial",
                ParseConfidence = 0.5,
                MExpressionSnippet = includeSnippet ? match.Value : null,
                ParseWarnings = new List<string> { "generic_navigation_pattern" }
            };

            AddSource(result, source);
        }
    }

    private static void ExtractFileAndWebSources(
        string mExpression,
        bool includeSnippet,
        ExtractedSourcesResult result)
    {
        ExtractExcelSources(mExpression, includeSnippet, result);

        foreach (Match match in WebContentsPattern.Matches(mExpression))
        {
            AddSource(result, new SourceTableReference
            {
                Name = match.Groups[1].Value,
                SourceType = "Web",
                FullyQualifiedName = match.Groups[1].Value,
                ParseStatus = "partial",
                ParseConfidence = 0.4,
                MExpressionSnippet = includeSnippet ? match.Value : null,
                ParseWarnings = new List<string> { "web_contents_pattern" }
            });
        }

        foreach (Match match in ODataFeedPattern.Matches(mExpression))
        {
            AddSource(result, new SourceTableReference
            {
                Name = match.Groups[1].Value,
                SourceType = "OData",
                FullyQualifiedName = match.Groups[1].Value,
                ParseStatus = "partial",
                ParseConfidence = 0.4,
                MExpressionSnippet = includeSnippet ? match.Value : null,
                ParseWarnings = new List<string> { "odata_feed_pattern" }
            });
        }
    }

    private static void ExtractExcelSources(
        string mExpression,
        bool includeSnippet,
        ExtractedSourcesResult result)
    {
        var workbookMatch = ExcelWorkbookPattern.Match(mExpression);
        if (!workbookMatch.Success)
            return;

        string? resolvedPath = workbookMatch.Groups["literalPath"].Success
            ? workbookMatch.Groups["literalPath"].Value
            : null;

        if (resolvedPath == null && workbookMatch.Groups["pathVar"].Success)
        {
            var varName = workbookMatch.Groups["pathVar"].Value;
            foreach (Match varMatch in ExcelPathVariablePattern.Matches(mExpression))
            {
                if (string.Equals(varMatch.Groups["varName"].Value, varName, StringComparison.OrdinalIgnoreCase))
                {
                    resolvedPath = varMatch.Groups["value"].Value;
                    break;
                }
            }
        }

        var sheetMatches = ExcelSheetNavigationPattern.Matches(mExpression);
        if (sheetMatches.Count == 0)
        {
            // Excel.Workbook(...) is present but the sheet/table name is selected indirectly (e.g. a
            // function parameter) rather than a literal -- report a lower-confidence source anchored on
            // the file path so this table doesn't silently disappear from the results entirely.
            var fallbackName = resolvedPath ?? "Excel.Workbook(...)";
            AddSource(result, new SourceTableReference
            {
                Name = fallbackName,
                SourceType = "Excel",
                FullyQualifiedName = fallbackName,
                ParseStatus = "partial",
                ParseConfidence = resolvedPath != null ? 0.5 : 0.3,
                MExpressionSnippet = includeSnippet ? workbookMatch.Value : null,
                ParseWarnings = resolvedPath != null
                    ? new List<string> { "excel_sheet_name_not_resolved" }
                    : new List<string> { "excel_sheet_name_not_resolved", "excel_path_not_resolved" }
            });
            return;
        }

        foreach (Match sheetMatch in sheetMatches)
        {
            var sheetName = sheetMatch.Groups["item"].Value;
            var fqn = resolvedPath != null ? $"{resolvedPath}!{sheetName}" : sheetName;
            AddSource(result, new SourceTableReference
            {
                Name = sheetName,
                SourceType = "Excel",
                FullyQualifiedName = fqn,
                ParseStatus = resolvedPath != null ? "success" : "partial",
                ParseConfidence = resolvedPath != null ? 0.9 : 0.6,
                MExpressionSnippet = includeSnippet ? sheetMatch.Value : null,
                ParseWarnings = resolvedPath != null
                    ? new List<string>()
                    : new List<string> { "excel_path_not_resolved" }
            });
        }
    }

    private static void AddSource(ExtractedSourcesResult result, SourceTableReference source)
    {
        var key = source.FullyQualifiedName ?? source.Name;
        if (string.IsNullOrWhiteSpace(key))
            return;

        if (result.SourcesByKey.TryGetValue(key, out var existing))
        {
            MergeWarnings(existing, source);
            return;
        }

        result.SourcesByKey[key] = source;
        result.Sources.Add(source);
    }

    private static void MergeWarnings(SourceTableReference existing, SourceTableReference incoming)
    {
        foreach (var warning in incoming.ParseWarnings)
        {
            if (!existing.ParseWarnings.Contains(warning, StringComparer.OrdinalIgnoreCase))
                existing.ParseWarnings.Add(warning);
        }
        existing.ParseConfidence = Math.Min(existing.ParseConfidence, incoming.ParseConfidence);
        if (existing.ParseStatus == "success" && incoming.ParseStatus != "success")
        {
            existing.ParseStatus = incoming.ParseStatus;
        }
    }

    private static string? BuildFqn(string? catalog, string? schema, string table)
    {
        if (!string.IsNullOrWhiteSpace(catalog) && !string.IsNullOrWhiteSpace(schema))
            return $"{catalog}.{schema}.{table}";
        if (!string.IsNullOrWhiteSpace(schema))
            return $"{schema}.{table}";
        return table;
    }

    private static Dictionary<string, string> ExtractColumnMappings(string mExpression)
    {
        var mappings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var match = RenameColumnsPattern.Match(mExpression);
        if (!match.Success)
            return mappings;

        var pairs = match.Groups["pairs"].Value;
        foreach (Match pairMatch in RenamePairPattern.Matches(pairs))
        {
            var source = pairMatch.Groups[1].Value;
            var target = pairMatch.Groups[2].Value;
            if (!string.IsNullOrWhiteSpace(source) && !string.IsNullOrWhiteSpace(target))
            {
                mappings[source] = target;
            }
        }

        return mappings;
    }
}

public class ExtractedSourcesResult
{
    public List<SourceTableReference> Sources { get; } = new();
    public Dictionary<string, SourceTableReference> SourcesByKey { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ParseWarnings { get; } = new();
    public Dictionary<string, string>? ColumnMappings { get; set; }
}
