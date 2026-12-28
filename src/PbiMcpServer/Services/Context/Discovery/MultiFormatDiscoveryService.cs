using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Services.Context.Discovery.Models;
using PbiMcpServer.Services.Context.Discovery.Parsers;
using PbiMcpServer.Services.Documentation;

namespace PbiMcpServer.Services.Context.Discovery;

/// <summary>
/// Orchestrates file discovery across all supported formats (JSON, DBML, TXT).
/// Provides unified discovery for the dynamic context loading system.
/// </summary>
public class MultiFormatDiscoveryService
{
    private readonly AutodocOutputDirectoryService _outputDirService;
    private readonly List<IFileFormatParser> _parsers;
    
    public MultiFormatDiscoveryService(
        AutodocOutputDirectoryService? outputDirService = null,
        IEnumerable<IFileFormatParser>? parsers = null,
        object? logger = null) // Logger parameter kept for API compatibility, not used
    {
        _outputDirService = outputDirService ?? new AutodocOutputDirectoryService();
        
        // Default parsers, ordered by priority (highest first)
        _parsers = (parsers?.ToList() ?? new List<IFileFormatParser>
        {
            new DbmlSchemaParser(),   // Priority 90 - DBML first (for .txt files with DBML content)
            new TextSchemaParser()    // Priority 50 - Generic text fallback
        }).OrderByDescending(p => p.Priority).ToList();
    }
    
    /// <summary>
    /// Discover and parse all supported files in the workspace.
    /// </summary>
    /// <param name="workspaceId">Workspace identifier</param>
    /// <param name="graphId">Optional graph identifier</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>List of parsed file information</returns>
    public async Task<List<ParsedFileInfo>> DiscoverAllFilesAsync(
        string workspaceId,
        string? graphId = null,
        CancellationToken cancellationToken = default)
    {
        var directory = _outputDirService.GetOutputDirectory(workspaceId, graphId);
        
        if (!Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException(
                $"Context directory not found at '{directory}'. " +
                "Ensure ABIS Desktop has generated context for this workspace.");
        }
        
        return await DiscoverFromDirectoryAsync(directory, cancellationToken);
    }
    
    /// <summary>
    /// Discover files from a specific directory path.
    /// </summary>
    public async Task<List<ParsedFileInfo>> DiscoverFromDirectoryAsync(
        string directoryPath,
        CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"Directory not found: '{directoryPath}'");
        }
        
        var results = new List<ParsedFileInfo>();
        var allFiles = GetAllSupportedFiles(directoryPath);
        
        foreach (var filePath in allFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            
            try
            {
                var parser = FindParser(filePath);
                if (parser == null) continue;
                
                var info = await parser.ParseAsync(filePath, cancellationToken);
                if (info == null) continue;
                
                var validation = parser.Validate(info);
                info.ValidationWarnings.AddRange(validation.Warnings);
                
                if (!validation.IsValid)
                {
                    info.IsValid = false;
                }
                
                results.Add(info);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Skip files that fail to parse
            }
        }
        
        return results.OrderByDescending(r => r.Priority).ThenByDescending(r => r.Confidence.Score).ToList();
    }
    
    /// <summary>
    /// Get all files with supported extensions from a directory.
    /// </summary>
    private List<string> GetAllSupportedFiles(string directory)
    {
        var supportedExtensions = _parsers
            .SelectMany(p => p.SupportedExtensions)
            .Distinct()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        
        return Directory.GetFiles(directory)
            .Where(f => supportedExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(f => f) // Consistent ordering
            .ToList();
    }
    
    /// <summary>
    /// Find the appropriate parser for a file.
    /// Parsers are checked in priority order.
    /// </summary>
    private IFileFormatParser? FindParser(string filePath)
    {
        // Try parsers in priority order
        foreach (var parser in _parsers)
        {
            if (parser.CanParse(filePath))
            {
                return parser;
            }
        }
        
        return null;
    }
    
    /// <summary>
    /// Get summary of discovered files.
    /// </summary>
    public DiscoverySummary GetSummary(List<ParsedFileInfo> files)
    {
        return new DiscoverySummary
        {
            TotalFiles = files.Count,
            ByFormat = files.GroupBy(f => f.FileFormat).ToDictionary(g => g.Key, g => g.Count()),
            ByConfidence = files.GroupBy(f => f.Confidence.Level.ToString()).ToDictionary(g => g.Key, g => g.Count()),
            ValidFiles = files.Count(f => f.IsValid),
            InvalidFiles = files.Count(f => !f.IsValid),
            TotalCategories = files.SelectMany(f => f.DataCategories).Distinct().Count(),
            TotalKeywords = files.SelectMany(f => f.Keywords).Distinct().Count(),
            AverageConfidence = files.Any() ? files.Average(f => f.Confidence.Score) : 0
        };
    }
    
    /// <summary>
    /// Filter files by minimum confidence level.
    /// </summary>
    public List<ParsedFileInfo> FilterByConfidence(List<ParsedFileInfo> files, ConfidenceLevel minLevel)
    {
        return files.Where(f => f.IsValid && f.Confidence.Level >= minLevel).ToList();
    }
    
    /// <summary>
    /// Filter files by data category.
    /// </summary>
    public List<ParsedFileInfo> FilterByCategory(List<ParsedFileInfo> files, string category)
    {
        return files.Where(f => f.IsValid && f.DataCategories.Contains(category, StringComparer.OrdinalIgnoreCase)).ToList();
    }
    
    /// <summary>
    /// Search files by keyword.
    /// </summary>
    public List<ParsedFileInfo> SearchByKeyword(List<ParsedFileInfo> files, string keyword)
    {
        return files.Where(f => f.IsValid && f.Keywords.Any(k => k.Contains(keyword, StringComparison.OrdinalIgnoreCase))).ToList();
    }
}

/// <summary>
/// Summary of discovery results.
/// </summary>
public class DiscoverySummary
{
    public int TotalFiles { get; set; }
    public Dictionary<string, int> ByFormat { get; set; } = new();
    public Dictionary<string, int> ByConfidence { get; set; } = new();
    public int ValidFiles { get; set; }
    public int InvalidFiles { get; set; }
    public int TotalCategories { get; set; }
    public int TotalKeywords { get; set; }
    public double AverageConfidence { get; set; }
}
