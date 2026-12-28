using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Capabilities.Prerequisites;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Guidance;

/// <summary>
/// Service for capturing, storing, and retrieving prerequisites from discovery steps.
/// Prerequisites are stored in memory with a configurable TTL (default 30 minutes).
/// </summary>
public class PrerequisiteCaptureService
{
    private readonly FileLogger? _logger;
    private readonly ConcurrentDictionary<string, CapturedPrerequisiteEntry> _capturedPrerequisites = new();
    private readonly TimeSpan _defaultTtl = TimeSpan.FromMinutes(30);

    public PrerequisiteCaptureService(FileLogger? logger = null)
    {
        _logger = logger;
    }

    /// <summary>
    /// Captures an Excel import prerequisite from abis_inspect_excel_file response.
    /// </summary>
    public async Task<PrerequisiteCaptureResult> CaptureExcelImportAsync(
        JsonElement response,
        CancellationToken cancellationToken = default)
    {
        try
        {
            // Extract required fields
            if (!TryGetString(response, "filePath", out var filePath))
                return PrerequisiteCaptureResult.Fail("Missing required field: filePath", new[] { "filePath" });

            if (!TryGetString(response, "primarySheetName", out var sheetName))
                return PrerequisiteCaptureResult.Fail("Missing required field: primarySheetName", new[] { "primarySheetName" });

            if (!response.TryGetProperty("maxanColumnsFormat", out var columnsElement) ||
                columnsElement.ValueKind != JsonValueKind.Array)
                return PrerequisiteCaptureResult.Fail("Missing required field: maxanColumnsFormat", new[] { "maxanColumnsFormat" });

            if (!TryGetString(response, "mExpressionTemplate", out var mExpression))
                return PrerequisiteCaptureResult.Fail("Missing required field: mExpressionTemplate", new[] { "mExpressionTemplate" });

            // Parse columns
            var columns = new List<ExcelColumnPrerequisite>();
            var maxanColumns = new List<ColumnDefinition>();

            foreach (var col in columnsElement.EnumerateArray())
            {
                if (!TryGetString(col, "name", out var colName))
                    continue;
                if (!TryGetString(col, "data_type", out var colType))
                    colType = "String";

                columns.Add(new ExcelColumnPrerequisite
                {
                    Name = colName,
                    InferredType = colType,
                    PowerBiDataType = colType
                });

                maxanColumns.Add(new ColumnDefinition
                {
                    name = colName,
                    data_type = colType
                });
            }

            if (columns.Count == 0)
                return PrerequisiteCaptureResult.Fail("No columns found in maxanColumnsFormat");

            // Parse optional sample rows
            List<Dictionary<string, object?>>? sampleRows = null;
            if (response.TryGetProperty("sheets", out var sheetsElement) &&
                sheetsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var sheet in sheetsElement.EnumerateArray())
                {
                    if (TryGetString(sheet, "name", out var sName) && sName == sheetName)
                    {
                        if (sheet.TryGetProperty("sampleRows", out var samples) &&
                            samples.ValueKind == JsonValueKind.Array)
                        {
                            sampleRows = new List<Dictionary<string, object?>>();
                            foreach (var row in samples.EnumerateArray())
                            {
                                var rowDict = new Dictionary<string, object?>();
                                foreach (var prop in row.EnumerateObject())
                                {
                                    rowDict[prop.Name] = GetJsonValue(prop.Value);
                                }
                                sampleRows.Add(rowDict);
                            }
                        }
                        break;
                    }
                }
            }

            // Get row count
            var rowCount = 0;
            if (response.TryGetProperty("sheets", out var sheetsForCount) &&
                sheetsForCount.ValueKind == JsonValueKind.Array)
            {
                foreach (var sheet in sheetsForCount.EnumerateArray())
                {
                    if (TryGetString(sheet, "name", out var sName) && sName == sheetName)
                    {
                        if (sheet.TryGetProperty("rowCount", out var rc))
                            rowCount = rc.GetInt32();
                        break;
                    }
                }
            }

            var excelPrereq = new ExcelImportPrerequisites
            {
                FilePath = filePath,
                SheetName = sheetName,
                Columns = columns,
                MExpression = mExpression,
                MaxanColumnsFormat = maxanColumns,
                RowCount = rowCount,
                SampleRows = sampleRows
            };

            var captured = excelPrereq.ToCapturedPrerequisite();
            
            // Store with key based on file path
            var key = $"excel:{filePath}:{sheetName}";
            Store(key, captured);

            if (_logger != null)
                await _logger.LogInfoAsync(
                    $"Captured Excel import prerequisites: {captured.Summary}", 
                    cancellationToken);

            return PrerequisiteCaptureResult.Ok(captured);
        }
        catch (Exception ex)
        {
            return PrerequisiteCaptureResult.Fail($"Failed to capture Excel prerequisites: {ex.Message}");
        }
    }

    /// <summary>
    /// Captures a generic prerequisite from any capability response.
    /// </summary>
    public async Task<PrerequisiteCaptureResult> CaptureGenericAsync(
        string prerequisiteType,
        string sourceCapability,
        JsonElement response,
        IReadOnlyList<CaptureSelector> selectors,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var data = new Dictionary<string, object?>();
            var missingRequired = new List<string>();

            foreach (var selector in selectors)
            {
                var value = ExtractValue(response, selector.ResponsePath);
                
                if (value == null && selector.Required)
                {
                    missingRequired.Add(selector.StorageKey);
                    continue;
                }

                data[selector.StorageKey] = value;
            }

            if (missingRequired.Count > 0)
            {
                return PrerequisiteCaptureResult.Fail(
                    $"Missing required fields: {string.Join(", ", missingRequired)}",
                    missingRequired);
            }

            var captured = new CapturedPrerequisite
            {
                PrerequisiteType = prerequisiteType,
                SourceCapability = sourceCapability,
                Data = data,
                RawResponse = response,
                Summary = $"{prerequisiteType} from {sourceCapability}: {data.Count} values captured"
            };

            var key = $"{prerequisiteType}:{sourceCapability}:{Guid.NewGuid():N}";
            Store(key, captured);

            if (_logger != null)
                await _logger.LogInfoAsync(
                    $"Captured {prerequisiteType} prerequisites: {captured.Summary}",
                    cancellationToken);

            return PrerequisiteCaptureResult.Ok(captured);
        }
        catch (Exception ex)
        {
            return PrerequisiteCaptureResult.Fail($"Failed to capture prerequisites: {ex.Message}");
        }
    }

    /// <summary>
    /// Retrieves captured prerequisites by type and optional filter.
    /// </summary>
    public IReadOnlyList<CapturedPrerequisite> GetCaptured(
        string? prerequisiteType = null,
        string? sourceCapability = null)
    {
        var results = new List<CapturedPrerequisite>();
        var now = DateTime.UtcNow;

        foreach (var kvp in _capturedPrerequisites)
        {
            if (kvp.Value.ExpiresAt < now)
            {
                _capturedPrerequisites.TryRemove(kvp.Key, out _);
                continue;
            }

            var captured = kvp.Value.Prerequisite;

            if (prerequisiteType != null && 
                !string.Equals(captured.PrerequisiteType, prerequisiteType, StringComparison.OrdinalIgnoreCase))
                continue;

            if (sourceCapability != null &&
                !string.Equals(captured.SourceCapability, sourceCapability, StringComparison.OrdinalIgnoreCase))
                continue;

            results.Add(captured);
        }

        return results;
    }

    /// <summary>
    /// Gets Excel import prerequisites for a specific file/sheet.
    /// </summary>
    public ExcelImportPrerequisites? GetExcelPrerequisites(string filePath, string? sheetName = null)
    {
        var captured = GetCaptured("ExcelImport", "abis_inspect_excel_file");
        
        foreach (var prereq in captured)
        {
            if (prereq.Data.TryGetValue("filePath", out var fp) && 
                string.Equals(fp?.ToString(), filePath, StringComparison.OrdinalIgnoreCase))
            {
                if (sheetName == null || 
                    (prereq.Data.TryGetValue("sheetName", out var sn) && 
                     string.Equals(sn?.ToString(), sheetName, StringComparison.OrdinalIgnoreCase)))
                {
                    // Reconstruct the Excel prerequisites
                    return ReconstructExcelPrerequisites(prereq);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Clears all captured prerequisites.
    /// </summary>
    public void Clear()
    {
        _capturedPrerequisites.Clear();
    }

    /// <summary>
    /// Clears expired prerequisites.
    /// </summary>
    public int ClearExpired()
    {
        var removed = 0;
        var now = DateTime.UtcNow;

        foreach (var kvp in _capturedPrerequisites)
        {
            if (kvp.Value.ExpiresAt < now)
            {
                if (_capturedPrerequisites.TryRemove(kvp.Key, out _))
                    removed++;
            }
        }

        return removed;
    }

    private void Store(string key, CapturedPrerequisite captured, TimeSpan? ttl = null)
    {
        var entry = new CapturedPrerequisiteEntry
        {
            Prerequisite = captured,
            ExpiresAt = DateTime.UtcNow.Add(ttl ?? _defaultTtl)
        };

        _capturedPrerequisites[key] = entry;
    }

    private static bool TryGetString(JsonElement element, string propertyName, out string value)
    {
        value = string.Empty;
        if (element.TryGetProperty(propertyName, out var prop) && 
            prop.ValueKind == JsonValueKind.String)
        {
            value = prop.GetString() ?? string.Empty;
            return !string.IsNullOrEmpty(value);
        }
        return false;
    }

    private static object? GetJsonValue(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            _ => element.GetRawText()
        };
    }

    private static object? ExtractValue(JsonElement root, string path)
    {
        var current = root;
        var parts = path.Split('.');

        foreach (var part in parts)
        {
            if (current.TryGetProperty(part, out var next))
            {
                current = next;
            }
            else
            {
                return null;
            }
        }

        return GetJsonValue(current);
    }

    private static ExcelImportPrerequisites? ReconstructExcelPrerequisites(CapturedPrerequisite prereq)
    {
        try
        {
            if (!prereq.Data.TryGetValue("filePath", out var fpObj) || fpObj is not string filePath)
                return null;
            if (!prereq.Data.TryGetValue("sheetName", out var snObj) || snObj is not string sheetName)
                return null;
            if (!prereq.Data.TryGetValue("mExpression", out var meObj) || meObj is not string mExpression)
                return null;

            var columns = new List<ExcelColumnPrerequisite>();
            var maxanColumns = new List<ColumnDefinition>();

            if (prereq.Data.TryGetValue("columns", out var colsObj) && colsObj is IEnumerable<object> cols)
            {
                foreach (var col in cols)
                {
                    if (col is ExcelColumnPrerequisite ecp)
                    {
                        columns.Add(ecp);
                        maxanColumns.Add(new ColumnDefinition { name = ecp.Name, data_type = ecp.PowerBiDataType });
                    }
                }
            }

            if (columns.Count == 0)
                return null;

            var rowCount = 0;
            if (prereq.Data.TryGetValue("rowCount", out var rcObj) && rcObj is int rc)
                rowCount = rc;

            return new ExcelImportPrerequisites
            {
                FilePath = filePath,
                SheetName = sheetName,
                Columns = columns,
                MExpression = mExpression,
                MaxanColumnsFormat = maxanColumns,
                RowCount = rowCount
            };
        }
        catch
        {
            return null;
        }
    }

    private record CapturedPrerequisiteEntry
    {
        public required CapturedPrerequisite Prerequisite { get; init; }
        public required DateTime ExpiresAt { get; init; }
    }
}

