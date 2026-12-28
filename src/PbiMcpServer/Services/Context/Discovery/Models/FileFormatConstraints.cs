using System.Collections.Generic;

namespace PbiMcpServer.Services.Context.Discovery.Models;

/// <summary>
/// Configuration for file format constraints.
/// Based on user agreement for TXT file sizes.
/// </summary>
public static class FileFormatConstraints
{
    /// <summary>
    /// Maximum file sizes per format (in bytes).
    /// TXT: 100KB per user agreement - "I promise to keep TXT small"
    /// </summary>
    public static readonly Dictionary<string, long> MaxSizes = new()
    {
        ["json"] = 50 * 1024 * 1024,    // 50 MB
        ["txt"] = 100 * 1024,            // 100 KB (user agreement)
        ["dbml"] = 100 * 1024,           // 100 KB
        ["csv"] = 1 * 1024 * 1024,       // 1 MB
        ["yaml"] = 1 * 1024 * 1024,      // 1 MB
    };
    
    /// <summary>
    /// Get max size for a file extension.
    /// </summary>
    public static long GetMaxSize(string extension)
    {
        var ext = extension.TrimStart('.').ToLowerInvariant();
        return MaxSizes.TryGetValue(ext, out var size) ? size : 100 * 1024; // Default 100KB
    }
    
    /// <summary>
    /// Minimum confidence required per format.
    /// </summary>
    public static readonly Dictionary<string, ConfidenceLevel> MinConfidence = new()
    {
        ["json"] = ConfidenceLevel.Medium,
        ["txt"] = ConfidenceLevel.Medium,
        ["dbml"] = ConfidenceLevel.Medium,
        ["csv"] = ConfidenceLevel.Medium,
    };
    
    /// <summary>
    /// User agreement message for size limits.
    /// </summary>
    public const string TxtSizeAgreement = 
        "Per user agreement, TXT files must be kept under 100KB for reliable processing. " +
        "This ensures fast parsing and predictable behavior.";
    
    /// <summary>
    /// TXT file size limit in bytes (100KB).
    /// </summary>
    public const long TxtMaxSizeBytes = 100 * 1024;
    
    /// <summary>
    /// JSON file size limit in bytes (50MB).
    /// </summary>
    public const long JsonMaxSizeBytes = 50 * 1024 * 1024;
    
    /// <summary>
    /// DBML file size limit in bytes (100KB).
    /// </summary>
    public const long DbmlMaxSizeBytes = 100 * 1024;
}

