using System;
using System.Collections.Generic;

namespace PbiMcpServer.Services.Context.Discovery.Models;

/// <summary>
/// Unified model for parsed file information from any format.
/// </summary>
public class ParsedFileInfo
{
    // File identification
    public string FileName { get; set; } = string.Empty;
    public string FullPath { get; set; } = string.Empty;
    public string FileFormat { get; set; } = string.Empty;  // "JSON", "DBML", "TXT", "CSV"
    public string FileType { get; set; } = string.Empty;    // Inferred type (e.g., "AnalysisContext", "Schema")
    
    // Size & metadata
    public long FileSizeBytes { get; set; }
    public DateTime LastModified { get; set; }
    
    // Inferred metadata
    public string Description { get; set; } = string.Empty;
    public List<string> DataCategories { get; set; } = new();
    public List<string> Keywords { get; set; } = new();
    public int Priority { get; set; } = 5;
    
    // Structure information
    public Dictionary<string, object> Structure { get; set; } = new();
    
    // For JSON files
    public List<string> TopLevelProperties { get; set; } = new();
    public List<string> ArrayNames { get; set; } = new();
    
    // For DBML files
    public List<DbmlTable>? Tables { get; set; }
    public List<DbmlRelationship>? Relationships { get; set; }
    
    // For text files
    public int LineCount { get; set; }
    public TextFormat DetectedFormat { get; set; }
    
    // Confidence & validation
    public InferenceConfidence Confidence { get; set; } = new();
    public bool IsValid { get; set; } = true;
    public List<string> ValidationWarnings { get; set; } = new();
}

/// <summary>
/// Confidence scoring for inferred metadata.
/// </summary>
public class InferenceConfidence
{
    public ConfidenceLevel Level { get; set; } = ConfidenceLevel.Medium;
    public double Score { get; set; } = 0.5;
    public List<string> ReasonsCertain { get; set; } = new();
    public List<string> ReasonsUncertain { get; set; } = new();
    public string Recommendation { get; set; } = string.Empty;
}

/// <summary>
/// Confidence levels for schema inference.
/// </summary>
public enum ConfidenceLevel
{
    VeryLow = 1,      // < 30% confidence - Do not use
    Low = 2,          // 30-50% - Use with caution
    Medium = 3,       // 50-70% - Generally reliable
    High = 4,         // 70-90% - Highly reliable
    VeryHigh = 5      // > 90% - Known/validated file
}

/// <summary>
/// Detected text format types.
/// </summary>
public enum TextFormat
{
    Unknown,
    DBML,
    CSV,
    TSV,
    KeyValue,
    Markdown,
    Structured,
    PlainText
}

