using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PbiMcpServer.Infrastructure.Formatting;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Analysis;

namespace PbiMcpServer.Capabilities.Analysis;

/// <summary>
/// pbi_profile_columns capability.
/// Profiles tables via a single EVALUATE TOPN per table — efficient, single-call per table.
/// Per-column output: name, TOM type, inferred type, type-mismatch flag, sampled values.
/// String columns also include dirty-data detection (dataQualityHint):
///   date_as_string, period_code_as_string, numeric_as_string, boolean_as_string, inconsistent_casing.
/// Optional: raw row preview (includeTablePreview = true).
/// </summary>
public class ProfileColumns : IMcpCapability
{
    private const int DefaultTopN             = 10;
    private const int DefaultMaxColumnsPerTable = 50;

    private readonly DaxQueryService _daxService;
    private readonly FileLogger?     _logger;

    public ProfileColumns(DaxQueryService daxService, FileLogger? logger = null)
    {
        _daxService = daxService ?? throw new ArgumentNullException(nameof(daxService));
        _logger     = logger;
    }

    public string Name => "model.profileColumns";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        List<string>? tableNames     = null;
        var topN                     = DefaultTopN;
        var maxColumnsPerTable       = DefaultMaxColumnsPerTable;
        var includeTablePreview      = false;

        if (parameters.HasValue)
        {
            if (parameters.Value.TryGetProperty("tables", out var tablesProp) && tablesProp.ValueKind == JsonValueKind.Array)
            {
                tableNames = new List<string>();
                foreach (var item in tablesProp.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.String)
                        tableNames.Add(item.GetString()!);
            }

            if (parameters.Value.TryGetProperty("topN", out var topNProp) && topNProp.ValueKind == JsonValueKind.Number)
                topN = Math.Clamp(topNProp.GetInt32(), 1, 1000);

            if (parameters.Value.TryGetProperty("maxColumnsPerTable", out var maxColProp) && maxColProp.ValueKind == JsonValueKind.Number)
                maxColumnsPerTable = Math.Max(1, maxColProp.GetInt32());

            if (parameters.Value.TryGetProperty("includeTablePreview", out var previewProp) && previewProp.ValueKind == JsonValueKind.True)
                includeTablePreview = true;
        }

        if (tableNames == null || tableNames.Count == 0)
            return new { success = false, error = "Missing required parameter: tables (array of table names)." };

        if (_logger != null)
            await _logger.LogInfoAsync($"[ProfileColumns] Profiling {tableNames.Count} tables, topN={topN}", cancellationToken);

        var startTime      = DateTime.UtcNow;
        var tableProfiles  = new List<object>();
        var totalColumns   = 0;
        var profiledColumns = 0;
        var typeMismatches  = 0;

        foreach (var tableName in tableNames)
        {
            try
            {
                var profile = await ProfileTableAsync(tableName, topN, maxColumnsPerTable, includeTablePreview, cancellationToken);
                // Only include 'preview' key when it has data — omitting the key entirely avoids
                // null-vs-absent contract violations in downstream Zod schema validation.
                if (profile.Preview != null)
                {
                    tableProfiles.Add(new
                    {
                        tableName       = profile.TableName,
                        columns         = profile.Columns,
                        totalColumns    = profile.TotalColumns,
                        profiledColumns = profile.ProfiledColumns,
                        typeMismatches  = profile.TypeMismatches,
                        preview         = profile.Preview,
                    });
                }
                else
                {
                    tableProfiles.Add(new
                    {
                        tableName       = profile.TableName,
                        columns         = profile.Columns,
                        totalColumns    = profile.TotalColumns,
                        profiledColumns = profile.ProfiledColumns,
                        typeMismatches  = profile.TypeMismatches,
                    });
                }
                totalColumns    += profile.TotalColumns;
                profiledColumns += profile.ProfiledColumns;
                typeMismatches  += profile.TypeMismatches;
            }
            catch (Exception ex)
            {
                if (_logger != null)
                    await _logger.LogWarningAsync($"[ProfileColumns] Failed to profile table '{tableName}': {ex.Message}", cancellationToken);

                tableProfiles.Add(new
                {
                    tableName,
                    error           = $"Profiling failed: {ex.Message}",
                    columns         = Array.Empty<object>(),
                    totalColumns    = 0,
                    profiledColumns = 0,
                    typeMismatches  = 0,
                });
            }
        }

        var elapsedMs = (int)(DateTime.UtcNow - startTime).TotalMilliseconds;

        if (_logger != null)
            await _logger.LogInfoAsync($"[ProfileColumns] Done in {elapsedMs}ms — {tableProfiles.Count} tables, {profiledColumns}/{totalColumns} columns profiled", cancellationToken);

        return new
        {
            success = true,
            tables  = tableProfiles,
            summary = new
            {
                totalTables     = tableNames.Count,
                profiledTables  = tableProfiles.Count,
                totalColumns,
                profiledColumns,
                typeMismatches,
                elapsedMs,
            },
        };
    }

    // ── per-table profiling ────────────────────────────────────────────────────

    private async Task<TableProfile> ProfileTableAsync(
        string            tableName,
        int               topN,
        int               maxColumnsPerTable,
        bool              includePreview,
        CancellationToken cancellationToken)
    {
        var daxQuery  = $"EVALUATE TOPN({topN}, '{EscT(tableName)}')";
        var dataTable = await _daxService.ExecuteQueryAsync(daxQuery, cancellationToken);

        var allCols = dataTable.Columns.Cast<DataColumn>().Take(maxColumnsPerTable).ToList();
        var profile = new TableProfile
        {
            TableName    = tableName,
            TotalColumns = allCols.Count,
        };

        if (dataTable.Rows.Count == 0)
        {
            // Empty table: report column schema but no per-column stats
            profile.ProfiledColumns = 0;
            return profile;
        }

        var rows = dataTable.Rows.Cast<DataRow>().ToList();

        if (includePreview)
        {
            profile.Preview = rows
                .Select(row => allCols.ToDictionary(
                    c => BareColName(c.ColumnName),
                    c => SerializeValue(row[c] is DBNull ? null : row[c])))
                .ToList();
        }

        foreach (var col in allCols)
        {
            var bare    = BareColName(col.ColumnName);
            var tomType = ClrTypeName(col.DataType);

            var sampleValues = rows
                .Select(r => r[col] is DBNull ? null : r[col])
                .Where(v => v != null)
                .ToList();

            if (sampleValues.Count == 0)
            {
                profile.Columns.Add(new
                {
                    name           = bare,
                    tomType,
                    inferredType   = "null",
                    typeMismatch   = false,
                    sampledValues  = Array.Empty<object?>(),
                    dataQualityHint = (object?)null,
                });
                profile.ProfiledColumns++;
                continue;
            }

            var inferredType = InferTypeFromValues(sampleValues);
            var isMismatch   = !TypesMatch(tomType, inferredType);
            if (isMismatch) profile.TypeMismatches++;

            // Dirty-data detection for string columns only
            object? hint = null;
            if (tomType == "string")
            {
                var stringVals = sampleValues.OfType<string>().Cast<object?>().ToList();
                var dqHint     = DetectDirtyDataPatterns(bare, tomType, stringVals);
                if (dqHint != null)
                    hint = new
                    {
                        issue          = dqHint.Issue,
                        severity       = dqHint.Severity,
                        description    = dqHint.Description,
                        detectedFormat = dqHint.DetectedFormat,
                        sampleMatches  = dqHint.SampleMatches,
                        recommendation = dqHint.Recommendation,
                    };
            }

            profile.Columns.Add(new
            {
                name            = bare,
                tomType,
                inferredType,
                typeMismatch    = isMismatch,
                sampledValues   = sampleValues.Take(5).Select(SerializeValue).ToList(),
                dataQualityHint = hint,
            });
            profile.ProfiledColumns++;
        }

        return profile;
    }

    // ── type helpers ──────────────────────────────────────────────────────────

    private static string InferTypeFromValues(List<object?> values)
    {
        var first = values.FirstOrDefault(v => v != null);
        if (first == null) return "null";

        if (first is bool)                         return "boolean";
        if (first is DateTime or DateTimeOffset)   return "datetime";
        if (first is long or int or short or byte) return "integer";
        if (first is decimal or double or float)   return "decimal";

        if (first is string s)
        {
            if (long.TryParse(s, out _))   return "integer";
            if (double.TryParse(s, out _)) return "decimal";
            if (DateTime.TryParse(s, out _)) return "datetime";
            return "string";
        }

        return "unknown";
    }

    private static bool TypesMatch(string tomType, string inferredType)
    {
        if (tomType == inferredType) return true;
        if ((tomType is "int64" or "int32" or "int16" or "byte") && inferredType == "integer") return true;
        if ((tomType is "double" or "decimal" or "single") && inferredType == "decimal") return true;
        if (tomType == "datetime" && inferredType == "datetime") return true;
        if (tomType == "boolean" && inferredType == "boolean") return true;
        if (tomType == "string"  && inferredType == "string")  return true;
        return false;
    }

    private static string ClrTypeName(Type t)
    {
        if (t == typeof(bool))           return "boolean";
        if (t == typeof(DateTime))       return "datetime";
        if (t == typeof(DateTimeOffset)) return "datetime";
        if (t == typeof(long))           return "int64";
        if (t == typeof(int))            return "int32";
        if (t == typeof(short))          return "int16";
        if (t == typeof(byte))           return "byte";
        if (t == typeof(decimal))        return "decimal";
        if (t == typeof(double))         return "double";
        if (t == typeof(float))          return "single";
        if (t == typeof(string))         return "string";
        return t.Name.ToLowerInvariant();
    }

    // ── DAX name helpers ──────────────────────────────────────────────────────

    private static string BareColName(string n)
    {
        var b = n.LastIndexOf('[');
        if (b >= 0 && n.EndsWith("]")) return n.Substring(b + 1, n.Length - b - 2);
        return n.StartsWith("[") && n.EndsWith("]") ? n[1..^1] : n;
    }

    private static string EscT(string s) => s.Replace("'", "''");

    // ── serialisation ─────────────────────────────────────────────────────────

    internal static object? SerializeValue(object? v)
    {
        return v switch
        {
            null                                                             => null,
            // Model dates have no time zone: return them as stored, never shifted to UTC.
            DateTime dt                                                      => ModelDateTimeFormat.Format(dt),
            DateTimeOffset dto                                               => ModelDateTimeFormat.Format(dto),
            double d when double.IsNaN(d) || double.IsInfinity(d)           => d.ToString(CultureInfo.InvariantCulture),
            float  f when float.IsNaN(f)  || float.IsInfinity(f)            => f.ToString(CultureInfo.InvariantCulture),
            byte[] bytes                                                     => Convert.ToBase64String(bytes),
            Guid   guid                                                      => guid.ToString(),
            _                                                                => v,
        };
    }

    // ── dirty-data detection ──────────────────────────────────────────────────

    private static DataQualityHint? DetectDirtyDataPatterns(string columnName, string tomType, List<object?> sampleValues)
    {
        var stringValues = sampleValues
            .OfType<string>()
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Take(20)
            .ToList();

        if (stringValues.Count == 0) return null;

        var datePattern = DetectDatePatterns(stringValues);
        if (datePattern != null)
            return new DataQualityHint
            {
                Issue          = "date_as_string",
                Severity       = "high",
                Description    = $"Column contains date values stored as text ({datePattern.DetectedFormat})",
                DetectedFormat = datePattern.DetectedFormat,
                SampleMatches  = datePattern.Samples,
                Recommendation = datePattern.Recommendation,
            };

        var periodPattern = DetectPeriodPatterns(stringValues);
        if (periodPattern != null)
            return new DataQualityHint
            {
                Issue          = "period_code_as_string",
                Severity       = "medium",
                Description    = $"Column contains period/fiscal codes as text ({periodPattern.DetectedFormat})",
                DetectedFormat = periodPattern.DetectedFormat,
                SampleMatches  = periodPattern.Samples,
                Recommendation = periodPattern.Recommendation,
            };

        if (tomType == "string")
        {
            var numericCount = stringValues.Count(s => double.TryParse(s.Replace(",", "").Replace(" ", ""), out _));
            if (numericCount > stringValues.Count * 0.7)
            {
                var hasDecimals = stringValues.Any(s => s.Contains('.') && double.TryParse(s.Replace(",", ""), out _));
                return new DataQualityHint
                {
                    Issue          = "numeric_as_string",
                    Severity       = "high",
                    Description    = $"Column contains {(hasDecimals ? "decimal" : "integer")} values stored as text",
                    DetectedFormat = hasDecimals ? "decimal_in_string" : "integer_in_string",
                    SampleMatches  = stringValues.Take(3).ToList(),
                    Recommendation = $"Convert to {(hasDecimals ? "Decimal" : "Int64")} type for proper aggregation and sorting.",
                };
            }
        }

        var boolCount = stringValues.Count(s =>
            s.Equals("Yes",   StringComparison.OrdinalIgnoreCase) || s.Equals("No",    StringComparison.OrdinalIgnoreCase) ||
            s.Equals("True",  StringComparison.OrdinalIgnoreCase) || s.Equals("False", StringComparison.OrdinalIgnoreCase) ||
            s.Equals("Y",     StringComparison.OrdinalIgnoreCase) || s.Equals("N",     StringComparison.OrdinalIgnoreCase) ||
            s.Equals("1",     StringComparison.OrdinalIgnoreCase) || s.Equals("0",     StringComparison.OrdinalIgnoreCase));

        if (boolCount > stringValues.Count * 0.8 && stringValues.Distinct(StringComparer.OrdinalIgnoreCase).Count() <= 3)
            return new DataQualityHint
            {
                Issue          = "boolean_as_string",
                Severity       = "low",
                Description    = "Column contains boolean-like values stored as text",
                DetectedFormat = "boolean_in_string",
                SampleMatches  = stringValues.Distinct(StringComparer.OrdinalIgnoreCase).Take(3).ToList(),
                Recommendation = "Convert to Boolean type or standardize to consistent values (True/False).",
            };

        var distinct            = stringValues.Distinct(StringComparer.Ordinal).ToList();
        var distinctInsensitive = stringValues.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (distinct.Count > distinctInsensitive.Count && distinctInsensitive.Count <= 20)
        {
            var duplicates = distinct
                .GroupBy(s => s.ToUpperInvariant())
                .Where(g => g.Count() > 1)
                .SelectMany(g => g)
                .Take(4)
                .ToList();
            return new DataQualityHint
            {
                Issue          = "inconsistent_casing",
                Severity       = "medium",
                Description    = $"Column has {distinct.Count} distinct values but only {distinctInsensitive.Count} case-insensitive — likely duplicates",
                DetectedFormat = "mixed_case",
                SampleMatches  = duplicates,
                Recommendation = "Standardize casing in Power Query (Text.Proper or Text.Upper).",
            };
        }

        return null;
    }

    private static PatternMatch? DetectDatePatterns(List<string> values)
    {
        if (values.Count(v => Regex.IsMatch(v, @"^\d{4}-\d{2}-\d{2}")) > values.Count * 0.6)
            return new PatternMatch { DetectedFormat = "ISO 8601 (yyyy-MM-dd)", Samples = values.Take(3).ToList(), Recommendation = "Convert to Date/DateTime type." };

        if (values.Count(v => Regex.IsMatch(v, @"^\d{1,2}/\d{1,2}/\d{4}")) > values.Count * 0.6)
            return new PatternMatch { DetectedFormat = "US date (M/d/yyyy)", Samples = values.Take(3).ToList(), Recommendation = "Convert to Date type. In Power Query: Date.FromText([Column], \"en-US\")." };

        if (values.Count(v => Regex.IsMatch(v, @"^\d{1,2}[./]\d{1,2}[./]\d{4}")) > values.Count * 0.6)
            return new PatternMatch { DetectedFormat = "European date (d.M.yyyy)", Samples = values.Take(3).ToList(), Recommendation = "Convert to Date type. In Power Query: Date.FromText([Column], \"de-DE\")." };

        if (values.Count(v => Regex.IsMatch(v, @"(?i)^(jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)\w*\s*\d{4}$") ||
                              Regex.IsMatch(v, @"^\d{4}[-/](jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)", RegexOptions.IgnoreCase)) > values.Count * 0.5)
            return new PatternMatch { DetectedFormat = "Month-Year text (e.g., Jan 2024)", Samples = values.Take(3).ToList(), Recommendation = "Create a proper Date column (first of month) for time intelligence." };

        if (values.Count(v => Regex.IsMatch(v, @"^\d{8}$") && int.TryParse(v.Substring(4, 2), out var m) && m >= 1 && m <= 12) > values.Count * 0.6)
            return new PatternMatch { DetectedFormat = "Compact date (yyyyMMdd)", Samples = values.Take(3).ToList(), Recommendation = "Convert using DAX: DATE(LEFT([Col],4), MID([Col],5,2), RIGHT([Col],2))." };

        if (values.Count(LooksLikeDateNotNumber) > values.Count * 0.6)
            return new PatternMatch { DetectedFormat = "Mixed/parseable date formats", Samples = values.Take(3).ToList(), Recommendation = "Standardize in Power Query before loading." };

        return null;
    }

    /// <summary>
    /// True only if the value parses as a date AND does not also parse as a plain number. Needed because
    /// the bare DateTime.TryParse(v, out _) overload uses CultureInfo.CurrentCulture, which on a non-English
    /// (e.g. de-DE) machine can spuriously accept comma-decimal numbers like "17,5" as a date -- this was
    /// observed misclassifying real rent-per-m2/currency columns as "date_as_string" (see
    /// MCP_LIVE_MODEL_AUDIT.md, finding M2). A value that is unambiguously numeric (invariant "." or
    /// common European "," decimal separator) is never treated as a date candidate.
    /// </summary>
    private static bool LooksLikeDateNotNumber(string v)
    {
        if (double.TryParse(v, NumberStyles.Float | NumberStyles.AllowThousands, CultureInfo.InvariantCulture, out _))
            return false;
        if (double.TryParse(v.Replace(".", "").Replace(",", "."), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            return false;

        return DateTime.TryParse(v, CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    private static PatternMatch? DetectPeriodPatterns(List<string> values)
    {
        if (values.Count(v => Regex.IsMatch(v, @"(?i)^FY\s*\d{2,4}$")) > values.Count * 0.5)
            return new PatternMatch { DetectedFormat = "Fiscal year (FY2024)", Samples = values.Take(3).ToList(), Recommendation = "Extract numeric year for sorting." };

        if (values.Count(v => Regex.IsMatch(v, @"(?i)(Q[1-4]\s*[-/]?\s*\d{4}|\d{4}\s*[-/]?\s*Q[1-4])")) > values.Count * 0.5)
            return new PatternMatch { DetectedFormat = "Quarter-Year (Q1 2024)", Samples = values.Take(3).ToList(), Recommendation = "Create proper Date column for time intelligence." };

        if (values.Count(IsPlausibleYearMonth) > values.Count * 0.5)
        {
            var sep = values.Any(v => v.Contains('-') || v.Contains('/'));
            return new PatternMatch { DetectedFormat = sep ? "Year-Month (yyyy-MM)" : "Year-Month compact (yyyyMM)", Samples = values.Take(3).ToList(), Recommendation = "Convert: DATE(LEFT([Col],4), RIGHT([Col],2), 1)." };
        }

        if (values.Count(v => Regex.IsMatch(v, @"(?i)^CY\s*\d{2,4}$")) > values.Count * 0.3)
            return new PatternMatch { DetectedFormat = "Calendar year (CY2024)", Samples = values.Take(3).ToList(), Recommendation = "Extract numeric year." };

        if (values.Count(v => Regex.IsMatch(v, @"(?i)(H[12]\s*[-/]?\s*\d{4}|\d{4}\s*[-/]?\s*H[12])")) > values.Count * 0.5)
            return new PatternMatch { DetectedFormat = "Half-Year (H1 2024)", Samples = values.Take(3).ToList(), Recommendation = "Create proper Date column for time intelligence." };

        return null;
    }

    /// <summary>
    /// A 6-digit numeric string is only a plausible "yyyyMM" period code if the first 4 digits fall in a
    /// reasonable year range AND the last 2 digits are a valid month (1-12). Without this check, the
    /// pattern `^\d{4}[-/]?\d{2}$` matches ANY 6-digit number, which misclassified plain currency amounts
    /// like "552500" (a purchase price) as a period code (see MCP_LIVE_MODEL_AUDIT.md, finding M2) -- the
    /// same plausibility check the neighboring "Compact date (yyyyMMdd)" pattern already applies to its
    /// month component.
    /// </summary>
    private static bool IsPlausibleYearMonth(string v)
    {
        var match = Regex.Match(v, @"^(?<year>\d{4})[-/]?(?<month>\d{2})$");
        if (!match.Success)
            return false;

        var year = int.Parse(match.Groups["year"].Value);
        var month = int.Parse(match.Groups["month"].Value);
        return year is >= 1900 and <= 2100 && month is >= 1 and <= 12;
    }

    // ── inner types ───────────────────────────────────────────────────────────

    private class PatternMatch
    {
        public string       DetectedFormat { get; set; } = string.Empty;
        public List<string> Samples        { get; set; } = new();
        public string       Recommendation { get; set; } = string.Empty;
    }

    private class DataQualityHint
    {
        public string       Issue          { get; set; } = string.Empty;
        public string       Severity       { get; set; } = string.Empty;
        public string       Description    { get; set; } = string.Empty;
        public string       DetectedFormat { get; set; } = string.Empty;
        public List<string> SampleMatches  { get; set; } = new();
        public string       Recommendation { get; set; } = string.Empty;
    }

    private class TableProfile
    {
        public string       TableName       { get; set; } = string.Empty;
        public List<object> Columns         { get; set; } = new();
        public int          TotalColumns    { get; set; }
        public int          ProfiledColumns { get; set; }
        public int          TypeMismatches  { get; set; }
        public List<Dictionary<string, object?>>? Preview { get; set; }
    }
}
