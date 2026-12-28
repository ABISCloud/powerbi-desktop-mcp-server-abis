using System;
using System.Collections.Generic;
using System.Text.Json;

namespace PbiMcpServer.Capabilities.Prerequisites;

/// <summary>
/// Represents captured data from a prerequisite discovery step.
/// This enables workflow steps to capture output (like Excel sheet/column info)
/// for use by subsequent steps (like creating M partition tables).
/// </summary>
public record CapturedPrerequisite
{
    /// <summary>
    /// Unique identifier for this captured prerequisite.
    /// </summary>
    public string Id { get; init; } = Guid.NewGuid().ToString();
    
    /// <summary>
    /// The type of prerequisite captured (e.g., "ExcelInspection", "ModelScan").
    /// </summary>
    public string PrerequisiteType { get; init; } = string.Empty;
    
    /// <summary>
    /// The source tool/capability that produced this data.
    /// </summary>
    public string SourceCapability { get; init; } = string.Empty;
    
    /// <summary>
    /// Timestamp when the prerequisite was captured.
    /// </summary>
    public DateTime CapturedAt { get; init; } = DateTime.UtcNow;
    
    /// <summary>
    /// The captured data as key-value pairs for easy access.
    /// </summary>
    public IReadOnlyDictionary<string, object?> Data { get; init; } = new Dictionary<string, object?>();
    
    /// <summary>
    /// Original raw JSON response from the source capability (for full fidelity).
    /// </summary>
    public JsonElement? RawResponse { get; init; }
    
    /// <summary>
    /// Human-readable summary of what was captured.
    /// </summary>
    public string Summary { get; init; } = string.Empty;
    
    /// <summary>
    /// List of downstream operations that can use this prerequisite.
    /// </summary>
    public IReadOnlyList<string> UsableBy { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Excel-specific prerequisite capture for Power Query M table creation.
/// Contains the exact data needed for manage_table with M partition.
/// </summary>
public record ExcelImportPrerequisites
{
    /// <summary>
    /// Full path to the Excel file.
    /// </summary>
    public required string FilePath { get; init; }
    
    /// <summary>
    /// The sheet name to import (REQUIRED for M expression).
    /// </summary>
    public required string SheetName { get; init; }
    
    /// <summary>
    /// Columns with their Power BI data types (REQUIRED for manage_table columns parameter).
    /// </summary>
    public required IReadOnlyList<ExcelColumnPrerequisite> Columns { get; init; }
    
    /// <summary>
    /// Pre-built M expression ready to use in manage_table.
    /// </summary>
    public required string MExpression { get; init; }
    
    /// <summary>
    /// Pre-formatted columns array ready for manage_table columns parameter.
    /// Format: [{"name": "ColName", "data_type": "String"}, ...]
    /// </summary>
    public required IReadOnlyList<ColumnDefinition> MaxanColumnsFormat { get; init; }
    
    /// <summary>
    /// Number of data rows in the source sheet.
    /// </summary>
    public int RowCount { get; init; }
    
    /// <summary>
    /// Sample data rows for verification (optional).
    /// </summary>
    public IReadOnlyList<Dictionary<string, object?>>? SampleRows { get; init; }
    
    /// <summary>
    /// Creates a CapturedPrerequisite from this Excel-specific data.
    /// </summary>
    public CapturedPrerequisite ToCapturedPrerequisite()
    {
        return new CapturedPrerequisite
        {
            PrerequisiteType = "ExcelImport",
            SourceCapability = "abis_inspect_excel_file",
            Summary = $"Excel file '{System.IO.Path.GetFileName(FilePath)}', sheet '{SheetName}', {Columns.Count} columns, {RowCount} rows",
            Data = new Dictionary<string, object?>
            {
                ["filePath"] = FilePath,
                ["sheetName"] = SheetName,
                ["columnCount"] = Columns.Count,
                ["rowCount"] = RowCount,
                ["columns"] = Columns,
                ["mExpression"] = MExpression,
                ["maxanColumnsFormat"] = MaxanColumnsFormat
            },
            UsableBy = new[]
            {
                "manage_table (operation: create, partition_type: M)",
                "create_powerquery_table"
            }
        };
    }
}

/// <summary>
/// Column definition captured from Excel inspection.
/// </summary>
public record ExcelColumnPrerequisite
{
    public required string Name { get; init; }
    public required string InferredType { get; init; }
    public required string PowerBiDataType { get; init; }
}

/// <summary>
/// Column definition in the format expected by manage_table.
/// </summary>
public record ColumnDefinition
{
    public required string name { get; init; }
    public required string data_type { get; init; }
}

/// <summary>
/// Workflow plan step that specifies prerequisite capture requirements.
/// </summary>
public record PrerequisiteCaptureStep
{
    /// <summary>
    /// The capability to call to gather prerequisites.
    /// </summary>
    public required string CapabilityName { get; init; }
    
    /// <summary>
    /// Parameters to pass to the capability.
    /// </summary>
    public IReadOnlyDictionary<string, object?>? Parameters { get; init; }
    
    /// <summary>
    /// What data to capture from the response (JsonPath-like selectors).
    /// </summary>
    public required IReadOnlyList<CaptureSelector> Capture { get; init; }
    
    /// <summary>
    /// Human-readable description of why this prerequisite is needed.
    /// </summary>
    public required string Purpose { get; init; }
    
    /// <summary>
    /// Which subsequent steps require this prerequisite.
    /// </summary>
    public IReadOnlyList<string>? RequiredBy { get; init; }
}

/// <summary>
/// Defines what to capture from a capability response.
/// </summary>
public record CaptureSelector
{
    /// <summary>
    /// The name to store the captured value under.
    /// </summary>
    public required string StorageKey { get; init; }
    
    /// <summary>
    /// Path to the value in the response (e.g., "primarySheetName", "maxanColumnsFormat").
    /// </summary>
    public required string ResponsePath { get; init; }
    
    /// <summary>
    /// Whether this capture is required (fail if not found).
    /// </summary>
    public bool Required { get; init; } = true;
    
    /// <summary>
    /// Human-readable description of what this value is.
    /// </summary>
    public string? Description { get; init; }
}

/// <summary>
/// Result of a prerequisite capture operation.
/// </summary>
public record PrerequisiteCaptureResult
{
    public bool Success { get; init; }
    public CapturedPrerequisite? CapturedData { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyList<string> MissingRequired { get; init; } = Array.Empty<string>();
    
    public static PrerequisiteCaptureResult Ok(CapturedPrerequisite captured) 
        => new() { Success = true, CapturedData = captured };
    
    public static PrerequisiteCaptureResult Fail(string message, IReadOnlyList<string>? missing = null)
        => new() { Success = false, ErrorMessage = message, MissingRequired = missing ?? Array.Empty<string>() };
}

