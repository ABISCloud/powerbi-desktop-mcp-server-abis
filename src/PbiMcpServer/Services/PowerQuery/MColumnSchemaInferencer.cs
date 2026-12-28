using System.Text.RegularExpressions;
using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Services.PowerQuery;

public sealed record InferredColumn(string Name, DataType DataType);

/// <summary>
/// Infers a column schema (names + TOM data types) from a Power Query M expression, so that
/// pbi_write_table can create explicit DataColumn objects on a new table.
///
/// WHY THIS EXISTS: the Analysis Services engine behind Power BI Desktop never infers columns from an
/// M partition expression in headless/TOM sessions -- schema inference is performed by Desktop's mashup
/// engine during "Close &amp; Apply", which cannot be triggered programmatically. A table created via TOM
/// with only an MPartitionSource therefore stays at 0 columns forever, no matter how often it is
/// refreshed (verified live; see MCP_LIVE_MODEL_AUDIT.md, finding H2). The established workaround --
/// the same one Tabular Editor users apply manually -- is to define the DataColumns explicitly
/// (Name + DataType + SourceColumn); with columns present, a normal refresh materializes and loads data.
///
/// This is a pragmatic regex-based pass over the most common schema-bearing M constructs, not an M
/// parser. Callers can always bypass it by passing explicit column specs.
/// </summary>
public static class MColumnSchemaInferencer
{
    // Table.TransformColumnTypes(X, {{"Col", Int64.Type}, {"Col2", type text}, ...})
    // The strongest signal: names AND types, and in Desktop-generated M it is usually the last
    // schema-shaping step, so its types win over earlier hints for the same column.
    private static readonly Regex TransformColumnTypesPattern = new(
        @"Table\.TransformColumnTypes\s*\(",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // A single {"Col", <type>} pair inside a TransformColumnTypes/AddColumn list.
    private static readonly Regex NameTypePairPattern = new(
        @"\{\s*""(?<name>[^""]+)""\s*,\s*(?<type>[A-Za-z][\w.]*(?:\s+[A-Za-z][\w.]*)?)\s*\}",
        RegexOptions.Compiled);

    // Table.AddColumn(X, "Col", each ..., <type>)  -- trailing type argument is optional in M.
    private static readonly Regex AddColumnPattern = new(
        @"Table\.AddColumn\s*\([^,]+,\s*""(?<name>[^""]+)""\s*,.*?(?:,\s*(?<type>[A-Za-z][\w.]*(?:\s+[A-Za-z][\w.]*)?)\s*)?\)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // Table.FromList(X, ..., {"Col1", "Col2"}, ...) -- column-name list, types unknown.
    private static readonly Regex FromListColumnsPattern = new(
        @"Table\.FromList\s*\([^{]*\{(?<names>\s*""[^""]+""(?:\s*,\s*""[^""]+"")*\s*)\}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // #table(type table [Col1 = Int64.Type, Col2 = text], ...) -- explicit ascribed table type.
    private static readonly Regex TableTypeRecordPattern = new(
        @"#table\s*\(\s*type\s+table\s*\[(?<fields>[^\]]+)\]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    // #table({"Col1", "Col2"}, ...) -- plain header-name list.
    private static readonly Regex TableHeaderListPattern = new(
        @"#table\s*\(\s*\{(?<names>\s*""[^""]+""(?:\s*,\s*""[^""]+"")*\s*)\}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex QuotedNamePattern = new(@"""(?<name>[^""]+)""", RegexOptions.Compiled);

    public static IReadOnlyList<InferredColumn> InferColumns(string? mExpression)
    {
        if (string.IsNullOrWhiteSpace(mExpression))
        {
            return Array.Empty<InferredColumn>();
        }

        // Ordered dictionary semantics: first appearance fixes position, later signals refine the type.
        var columns = new List<string>();
        var types = new Dictionary<string, DataType>(StringComparer.OrdinalIgnoreCase);

        void Upsert(string name, DataType type, bool overwrite)
        {
            if (string.IsNullOrWhiteSpace(name))
                return;
            if (!types.ContainsKey(name))
            {
                columns.Add(name);
                types[name] = type;
            }
            else if (overwrite)
            {
                types[name] = type;
            }
        }

        // Weakest signals first (names only), stronger typed signals afterwards with overwrite:true.
        foreach (Match m in FromListColumnsPattern.Matches(mExpression))
            foreach (Match n in QuotedNamePattern.Matches(m.Groups["names"].Value))
                Upsert(n.Groups["name"].Value, DataType.String, overwrite: false);

        foreach (Match m in TableHeaderListPattern.Matches(mExpression))
            foreach (Match n in QuotedNamePattern.Matches(m.Groups["names"].Value))
                Upsert(n.Groups["name"].Value, DataType.String, overwrite: false);

        foreach (Match m in TableTypeRecordPattern.Matches(mExpression))
        {
            foreach (var field in m.Groups["fields"].Value.Split(','))
            {
                var parts = field.Split('=', 2);
                if (parts.Length == 2)
                    Upsert(CleanFieldName(parts[0]), MapMType(parts[1].Trim()), overwrite: true);
            }
        }

        foreach (Match m in AddColumnPattern.Matches(mExpression))
        {
            var typeText = m.Groups["type"].Success ? m.Groups["type"].Value : null;
            Upsert(m.Groups["name"].Value, typeText != null ? MapMType(typeText) : DataType.String, overwrite: typeText != null);
        }

        foreach (Match call in TransformColumnTypesPattern.Matches(mExpression))
        {
            // Scan the balanced argument span of this call so pairs from unrelated later code
            // are not attributed to it.
            var span = ExtractBalancedSpan(mExpression, call.Index + call.Length - 1);
            foreach (Match pair in NameTypePairPattern.Matches(span))
                Upsert(pair.Groups["name"].Value, MapMType(pair.Groups["type"].Value), overwrite: true);
        }

        return columns.Select(name => new InferredColumn(name, types[name])).ToList();
    }

    private static string CleanFieldName(string raw)
    {
        var trimmed = raw.Trim();
        // Quoted identifier: #"My Col"
        var quoted = Regex.Match(trimmed, @"^#""(?<name>[^""]+)""$");
        return quoted.Success ? quoted.Groups["name"].Value : trimmed;
    }

    /// <summary>Extracts the text between the '(' at openParenIndex and its matching ')'.</summary>
    private static string ExtractBalancedSpan(string text, int openParenIndex)
    {
        var depth = 0;
        var inString = false;
        for (var i = openParenIndex; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '"')
            {
                // M escapes quotes by doubling them; a doubled quote stays inside the string.
                if (inString && i + 1 < text.Length && text[i + 1] == '"') { i++; continue; }
                inString = !inString;
                continue;
            }
            if (inString)
                continue;
            if (c == '(') depth++;
            else if (c == ')' && --depth == 0)
                return text.Substring(openParenIndex, i - openParenIndex + 1);
        }
        return text[openParenIndex..];
    }

    public static DataType MapMType(string mType)
    {
        var normalized = mType.Trim();
        if (normalized.StartsWith("type ", StringComparison.OrdinalIgnoreCase))
            normalized = normalized[5..].Trim();
        normalized = normalized.TrimEnd('}', ')', ',', ' ');

        return normalized.ToLowerInvariant() switch
        {
            "int64.type" or "int32.type" or "int16.type" or "int8.type" or "byte.type" => DataType.Int64,
            "number" or "double.type" or "single.type" or "percentage.type" => DataType.Double,
            "currency.type" or "decimal.type" => DataType.Decimal,
            "text" or "text.type" or "any" or "any.type" => DataType.String,
            "date" or "date.type" => DataType.DateTime,
            "datetime" or "datetime.type" or "datetimezone" or "datetimezone.type" or "time" or "time.type" => DataType.DateTime,
            "logical" or "logical.type" => DataType.Boolean,
            "duration" or "duration.type" => DataType.Double,
            "binary" or "binary.type" => DataType.Binary,
            _ => DataType.String
        };
    }
}
