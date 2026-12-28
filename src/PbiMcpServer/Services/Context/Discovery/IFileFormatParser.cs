using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Services.Context.Discovery.Models;

namespace PbiMcpServer.Services.Context.Discovery;

/// <summary>
/// Interface for file format parsers.
/// Each parser handles a specific file format and extracts schema/metadata.
/// </summary>
public interface IFileFormatParser
{
    /// <summary>Supported file extensions (e.g., ".json", ".txt", ".dbml")</summary>
    IReadOnlyList<string> SupportedExtensions { get; }
    
    /// <summary>Parser priority (higher = checked first)</summary>
    int Priority { get; }
    
    /// <summary>Maximum file size this parser accepts (bytes)</summary>
    long MaxFileSizeBytes { get; }
    
    /// <summary>Check if this parser can handle the file</summary>
    /// <param name="filePath">Path to the file</param>
    /// <param name="contentPreview">Optional preview of file content for format detection</param>
    bool CanParse(string filePath, string? contentPreview = null);
    
    /// <summary>Parse the file and extract schema/metadata</summary>
    /// <param name="filePath">Path to the file</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Parsed file information or null if parsing failed</returns>
    Task<ParsedFileInfo?> ParseAsync(string filePath, CancellationToken cancellationToken = default);
    
    /// <summary>Validate the parsed result</summary>
    /// <param name="info">Parsed file information to validate</param>
    /// <returns>Validation result with errors and warnings</returns>
    ValidationResult Validate(ParsedFileInfo info);
}

