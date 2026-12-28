using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Text.Json;
using PbiMcpServer.Infrastructure.Formatting;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Capabilities.Analysis;

/// <summary>
/// run_dax capability - Executes DAX (EVALUATE/DEFINE) queries against the connected Power BI model.
/// </summary>
public class RunDax : IMcpCapability
{
    private const int DefaultMaxRows = 1000;
    private const int MaxAllowedRows = 10000;

    private readonly DaxQueryService _daxService;
    private readonly TomConnectionManager? _connectionManager;
    private readonly FileLogger? _logger;

    public RunDax(DaxQueryService daxService, TomConnectionManager? connectionManager = null, FileLogger? logger = null)
    {
        _daxService = daxService ?? throw new ArgumentNullException(nameof(daxService));
        _connectionManager = connectionManager;
        _logger = logger;
    }

    public string Name => "model.runDax";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        string? query = null;
        var maxRows = DefaultMaxRows;

        if (parameters.HasValue)
        {
            if (parameters.Value.TryGetProperty("query", out var queryProp) && queryProp.ValueKind == JsonValueKind.String)
                query = queryProp.GetString();

            if (parameters.Value.TryGetProperty("maxRows", out var maxRowsProp) && maxRowsProp.ValueKind == JsonValueKind.Number)
                maxRows = maxRowsProp.GetInt32();
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return new
            {
                success = false,
                error = "Missing required parameter: query."
            };
        }

        if (maxRows <= 0)
        {
            return new
            {
                success = false,
                error = "Invalid parameter: maxRows must be greater than 0."
            };
        }

        if (maxRows > MaxAllowedRows)
            maxRows = MaxAllowedRows;

        query = query.Trim();
        if (!query.StartsWith("EVALUATE", StringComparison.OrdinalIgnoreCase) &&
            !query.StartsWith("DEFINE", StringComparison.OrdinalIgnoreCase))
        {
            return new
            {
                success = false,
                error = "DAX query must start with EVALUATE or DEFINE."
            };
        }

        if (_logger != null)
            await _logger.LogInfoAsync($"[RunDax] Executing DAX query: {Truncate(query, 100)}", cancellationToken);

        var validationError = ValidateReferencedIdentifiers(query);
        if (validationError != null)
        {
            return new
            {
                success = false,
                error = validationError,
                errorType = "DaxIdentifierValidationError",
                query = Truncate(query, 200)
            };
        }

        try
        {
            var startTime = DateTime.UtcNow;
            var dataTable = await _daxService.ExecuteQueryAsync(query, cancellationToken);
            var elapsedMs = (int)(DateTime.UtcNow - startTime).TotalMilliseconds;

            // Log performance warning for slow queries
            if (_logger != null && elapsedMs > 2000)
                await _logger.LogWarningAsync($"[RunDax] Slow query detected: {elapsedMs}ms - consider optimizing query or adding TOPN", cancellationToken);

            var columns = dataTable.Columns
                .Cast<DataColumn>()
                .Select(c => c.ColumnName)
                .ToArray();

            var totalRowCount = dataTable.Rows.Count;
            var rows = dataTable.Rows
                .Cast<DataRow>()
                .Take(maxRows)
                .Select(row =>
                {
                    var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    foreach (DataColumn col in dataTable.Columns)
                    {
                        var value = row[col] == DBNull.Value ? null : row[col];
                        dict[col.ColumnName] = SerializeValue(value);
                    }

                    return dict;
                })
                .ToList();

            var isTruncated = totalRowCount > maxRows;

            if (_logger != null)
            {
                await _logger.LogInfoAsync($"[RunDax] Query completed: {rows.Count} rows returned ({totalRowCount} total, truncated={isTruncated}), {elapsedMs}ms", cancellationToken);
            }

            return new
            {
                success = true,
                query = Truncate(query, 200),
                columns,
                rows,
                rowCount = rows.Count,
                totalRowCount,
                truncated = isTruncated,
                elapsedMs
            };
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"[RunDax] Query failed: {ex.Message}", ex, cancellationToken);

            return new
            {
                success = false,
                error = $"DAX query execution failed: {ex.Message}",
                errorType = ex.GetType().Name,
                query = Truncate(query, 200)
            };
        }
    }

    private static object? SerializeValue(object? value)
    {
        if (value == null)
            return null;

        // Model dates have no time zone: return them as stored, never shifted to UTC.
        if (value is DateTime dateTime)
            return ModelDateTimeFormat.Format(dateTime);

        if (value is DateTimeOffset dateTimeOffset)
            return ModelDateTimeFormat.Format(dateTimeOffset);

        // Handle numeric types - ensure proper JSON serialization
        if (value is decimal || value is double || value is float)
        {
            // Check for special values
            if (value is double d && (double.IsNaN(d) || double.IsInfinity(d)))
                return d.ToString(CultureInfo.InvariantCulture);
            if (value is float f && (float.IsNaN(f) || float.IsInfinity(f)))
                return f.ToString(CultureInfo.InvariantCulture);
            
            return value;
        }

        // Handle boolean - ensure lowercase for JSON
        if (value is bool b)
            return b;

        // Handle integers and other numeric types
        if (value is byte || value is sbyte || value is short || value is ushort ||
            value is int || value is uint || value is long || value is ulong)
            return value;

        // Handle strings - return as-is
        if (value is string s)
            return s;

        // Handle GUID
        if (value is Guid guid)
            return guid.ToString();

        // Handle byte arrays - convert to base64
        if (value is byte[] bytes)
            return Convert.ToBase64String(bytes);

        // Default: return as-is (for any other type)
        return value;
    }

    private static string Truncate(string value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
            return value;

        return value.Substring(0, maxLength) + "...";
    }

    private string? ValidateReferencedIdentifiers(string query)
    {
        if (_connectionManager == null)
            return null;

        try
        {
            var server = _connectionManager.GetServer();
            var database = server.Databases.Cast<Microsoft.AnalysisServices.Tabular.Database>().FirstOrDefault();
            var model = database?.Model;
            if (model == null)
                return null;

            // Capture explicit table[column] references and validate them before execution.
            var references = ExtractTableObjectReferences(query);
            if (references.Count == 0)
                return null;

            foreach (var reference in references)
            {
                var table = model.Tables
                    .Cast<Microsoft.AnalysisServices.Tabular.Table>()
                    .FirstOrDefault(t => string.Equals(t.Name, reference.TableName, StringComparison.OrdinalIgnoreCase));

                if (table == null)
                {
                    var tableSuggestions = FindClosestMatches(
                        reference.TableName,
                        model.Tables.Cast<Microsoft.AnalysisServices.Tabular.Table>().Select(t => t.Name),
                        5);

                    return tableSuggestions.Count == 0
                        ? $"DAX identifier validation failed: table '{reference.TableName}' was not found."
                        : $"DAX identifier validation failed: table '{reference.TableName}' was not found. Available tables (closest): {string.Join(", ", tableSuggestions.Select(s => $"'{s}'"))}.";
                }

                var column = table.Columns
                    .Cast<Microsoft.AnalysisServices.Tabular.Column>()
                    .FirstOrDefault(c => string.Equals(c.Name, reference.ObjectName, StringComparison.OrdinalIgnoreCase));
                if (column != null)
                    continue;

                var measure = table.Measures
                    .Cast<Microsoft.AnalysisServices.Tabular.Measure>()
                    .FirstOrDefault(m => string.Equals(m.Name, reference.ObjectName, StringComparison.OrdinalIgnoreCase));
                if (measure != null)
                    continue;

                var objectSuggestions = FindClosestMatches(
                    reference.ObjectName,
                    table.Columns.Cast<Microsoft.AnalysisServices.Tabular.Column>().Select(c => c.Name)
                        .Concat(table.Measures.Cast<Microsoft.AnalysisServices.Tabular.Measure>().Select(m => m.Name)),
                    8);

                return objectSuggestions.Count == 0
                    ? $"DAX identifier validation failed: '{reference.TableName}'[{reference.ObjectName}] was not found."
                    : $"DAX identifier validation failed: '{reference.TableName}'[{reference.ObjectName}] was not found. Available columns/measures in '{reference.TableName}' (closest): {string.Join(", ", objectSuggestions.Select(s => $"[{s}]"))}.";
            }
        }
        catch
        {
            // If metadata validation cannot run, let execution path produce the native DAX error.
            return null;
        }

        return null;
    }

    private static List<(string TableName, string ObjectName)> ExtractTableObjectReferences(string query)
    {
        var result = new List<(string TableName, string ObjectName)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Quoted table form: 'Table Name'[Column Name]
        var quotedMatches = Regex.Matches(query, @"'([^']+)'\[([^\]]+)\]");
        foreach (Match match in quotedMatches)
        {
            if (!match.Success || match.Groups.Count < 3)
                continue;

            var tableName = match.Groups[1].Value.Trim();
            var objectName = match.Groups[2].Value.Trim();
            var key = $"{tableName}|{objectName}";
            if (!string.IsNullOrWhiteSpace(tableName) && !string.IsNullOrWhiteSpace(objectName) && seen.Add(key))
                result.Add((tableName, objectName));
        }

        // Unquoted table form: TableName[ColumnName]
        var unquotedMatches = Regex.Matches(query, @"(?<!')\b([A-Za-z_][A-Za-z0-9_]*)\[([^\]]+)\]");
        foreach (Match match in unquotedMatches)
        {
            if (!match.Success || match.Groups.Count < 3)
                continue;

            var tableName = match.Groups[1].Value.Trim();
            var objectName = match.Groups[2].Value.Trim();
            var key = $"{tableName}|{objectName}";
            if (!string.IsNullOrWhiteSpace(tableName) && !string.IsNullOrWhiteSpace(objectName) && seen.Add(key))
                result.Add((tableName, objectName));
        }

        return result;
    }

    private static List<string> FindClosestMatches(string requestedName, IEnumerable<string> candidates, int maxResults)
    {
        var normalizedRequested = requestedName.Trim();
        if (string.IsNullOrEmpty(normalizedRequested))
            return new List<string>();

        return candidates
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(c => new { Name = c, Distance = Levenshtein(normalizedRequested, c) })
            .OrderBy(x => x.Distance)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .Select(x => x.Name)
            .ToList();
    }

    private static int Levenshtein(string a, string b)
    {
        var source = a ?? string.Empty;
        var target = b ?? string.Empty;
        var d = new int[source.Length + 1, target.Length + 1];

        for (var i = 0; i <= source.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= target.Length; j++) d[0, j] = j;

        for (var i = 1; i <= source.Length; i++)
        {
            for (var j = 1; j <= target.Length; j++)
            {
                var cost = char.ToLowerInvariant(source[i - 1]) == char.ToLowerInvariant(target[j - 1]) ? 0 : 1;
                d[i, j] = Math.Min(
                    Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1),
                    d[i - 1, j - 1] + cost);
            }
        }

        return d[source.Length, target.Length];
    }
}

