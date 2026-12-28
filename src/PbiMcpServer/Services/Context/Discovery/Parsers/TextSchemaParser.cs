using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Services.Context.Discovery.Models;

namespace PbiMcpServer.Services.Context.Discovery.Parsers;

/// <summary>
/// Generic parser for TXT files that aren't DBML.
/// Attempts to detect structure and extract useful metadata.
/// Lower confidence than specialized parsers.
/// Enforces 100KB size limit per user agreement.
/// </summary>
public class TextSchemaParser : IFileFormatParser
{
    public IReadOnlyList<string> SupportedExtensions => new[] { ".txt" };
    public int Priority => 50; // Lower priority (fallback after DBML parser)
    public long MaxFileSizeBytes => FileFormatConstraints.TxtMaxSizeBytes; // 100KB (user agreement)
    
    public bool CanParse(string filePath, string? contentPreview = null)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext == ".txt";
    }
    
    public async Task<ParsedFileInfo?> ParseAsync(string filePath, CancellationToken cancellationToken = default)
    {
        var fileInfo = new FileInfo(filePath);
        
        // Enforce size limit (user agreement: < 100KB)
        if (fileInfo.Length > MaxFileSizeBytes)
        {
            return new ParsedFileInfo
            {
                FileName = Path.GetFileName(filePath),
                FullPath = filePath,
                FileFormat = "TXT",
                IsValid = false,
                ValidationWarnings = {
                    $"TXT file too large: {fileInfo.Length / 1024}KB (max: {MaxFileSizeBytes / 1024}KB). " +
                    FileFormatConstraints.TxtSizeAgreement
                }
            };
        }
        
        var content = await File.ReadAllTextAsync(filePath, cancellationToken);
        var lines = content.Split('\n');
        
        var info = new ParsedFileInfo
        {
            FileName = Path.GetFileName(filePath),
            FullPath = filePath,
            FileFormat = "TXT",
            FileSizeBytes = fileInfo.Length,
            LastModified = fileInfo.LastWriteTimeUtc,
            LineCount = lines.Length,
            IsValid = true
        };
        
        // Detect text format
        info.DetectedFormat = DetectTextFormat(content, lines);
        
        // Process based on detected format
        switch (info.DetectedFormat)
        {
            case TextFormat.CSV:
            case TextFormat.TSV:
                ProcessCsvLikeText(info, lines);
                break;
            
            case TextFormat.KeyValue:
                ProcessKeyValueText(info, lines);
                break;
            
            case TextFormat.Markdown:
                ProcessMarkdownText(info, lines);
                break;
            
            case TextFormat.Structured:
                ProcessStructuredText(info, lines);
                break;
            
            default:
                ProcessPlainText(info, content, lines);
                break;
        }
        
        // Extract keywords from content
        info.Keywords.AddRange(ExtractKeywordsFromText(content));
        info.Keywords = info.Keywords.Distinct().ToList();
        
        // Calculate confidence based on format
        info.Confidence = CalculateTextConfidence(info);
        
        return info;
    }
    
    private static TextFormat DetectTextFormat(string content, string[] lines)
    {
        // Skip empty files
        if (lines.Length < 2)
            return TextFormat.PlainText;
        
        // CSV: Lines with consistent comma delimiters
        var firstNonEmpty = lines.FirstOrDefault(l => !string.IsNullOrWhiteSpace(l)) ?? "";
        var commaCount = firstNonEmpty.Count(c => c == ',');
        var tabCount = firstNonEmpty.Count(c => c == '\t');
        
        if (commaCount >= 2)
        {
            var consistentCommas = lines
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Take(10)
                .All(l => Math.Abs(l.Count(c => c == ',') - commaCount) <= 1);
            
            if (consistentCommas)
                return TextFormat.CSV;
        }
        
        if (tabCount >= 2)
        {
            var consistentTabs = lines
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .Take(10)
                .All(l => Math.Abs(l.Count(c => c == '\t') - tabCount) <= 1);
            
            if (consistentTabs)
                return TextFormat.TSV;
        }
        
        // Key-Value: Lines with "key = value" or "key: value" pattern
        var keyValuePattern = new Regex(@"^\s*[\w\-\.]+\s*[=:]\s*.+$");
        var keyValueCount = lines.Count(l => keyValuePattern.IsMatch(l));
        if (keyValueCount > lines.Length * 0.4 && keyValueCount >= 3)
            return TextFormat.KeyValue;
        
        // Markdown: Lines starting with #, ##, etc.
        var markdownCount = lines.Count(l => 
            l.TrimStart().StartsWith("#") || 
            l.TrimStart().StartsWith("- ") ||
            l.TrimStart().StartsWith("* ") ||
            l.TrimStart().StartsWith("```"));
        if (markdownCount > lines.Length * 0.15 && markdownCount >= 3)
            return TextFormat.Markdown;
        
        // Structured: Headers or sections
        var structuredIndicators = lines.Count(l =>
            (l.Length > 0 && l.All(c => c == '=' || c == '-' || c == ' ')) ||
            l.TrimStart().StartsWith("[") ||
            Regex.IsMatch(l, @"^\s*\d+\.\s+\w"));
        if (structuredIndicators >= 3)
            return TextFormat.Structured;
        
        return TextFormat.PlainText;
    }
    
    private static void ProcessCsvLikeText(ParsedFileInfo info, string[] lines)
    {
        info.FileType = "TabularData";
        info.DataCategories = new List<string> { "data", "tabular" };
        
        var nonEmptyLines = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        if (nonEmptyLines.Count == 0) return;
        
        // Extract header columns
        var delimiter = info.DetectedFormat == TextFormat.CSV ? ',' : '\t';
        var headers = nonEmptyLines[0].Split(delimiter).Select(h => h.Trim().Trim('"')).ToList();
        
        info.Structure["headers"] = headers;
        info.Structure["rowCount"] = nonEmptyLines.Count - 1;
        info.Structure["columnCount"] = headers.Count;
        
        info.Keywords.AddRange(headers.Where(h => h.Length > 2).Select(h => h.ToLowerInvariant()));
        
        info.Description = $"Tabular data ({info.DetectedFormat}) with {headers.Count} columns and {nonEmptyLines.Count - 1} rows. " +
                          $"Headers: {string.Join(", ", headers.Take(5))}{(headers.Count > 5 ? "..." : "")}";
        
        info.Priority = 6;
    }
    
    private static void ProcessKeyValueText(ParsedFileInfo info, string[] lines)
    {
        info.FileType = "Configuration";
        info.DataCategories = new List<string> { "config", "settings" };
        
        var keyValuePairs = new Dictionary<string, string>();
        var kvPattern = new Regex(@"^\s*([\w\-\.]+)\s*[=:]\s*(.+)$");
        
        foreach (var line in lines)
        {
            var match = kvPattern.Match(line);
            if (match.Success)
            {
                keyValuePairs[match.Groups[1].Value] = match.Groups[2].Value.Trim();
            }
        }
        
        info.Structure["keys"] = keyValuePairs.Keys.ToList();
        info.Structure["pairCount"] = keyValuePairs.Count;
        
        info.Keywords.AddRange(keyValuePairs.Keys.Where(k => k.Length > 2).Select(k => k.ToLowerInvariant()));
        
        info.Description = $"Configuration with {keyValuePairs.Count} key-value pairs. " +
                          $"Keys: {string.Join(", ", keyValuePairs.Keys.Take(5))}{(keyValuePairs.Count > 5 ? "..." : "")}";
        
        info.Priority = 5;
    }
    
    private static void ProcessMarkdownText(ParsedFileInfo info, string[] lines)
    {
        info.FileType = "Documentation";
        info.DataCategories = new List<string> { "documentation", "text" };
        
        // Extract headers
        var headers = lines
            .Where(l => l.TrimStart().StartsWith("#"))
            .Select(l => l.TrimStart('#', ' ').Trim())
            .Where(h => !string.IsNullOrEmpty(h))
            .ToList();
        
        info.Structure["headers"] = headers;
        info.Structure["sectionCount"] = headers.Count;
        
        // Add header words as keywords
        info.Keywords.AddRange(headers
            .SelectMany(h => h.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(w => w.Length > 3)
            .Select(w => w.ToLowerInvariant()));
        
        info.Description = $"Markdown documentation with {headers.Count} sections. " +
                          $"Topics: {string.Join(", ", headers.Take(3))}{(headers.Count > 3 ? "..." : "")}";
        
        info.Priority = 4;
    }
    
    private static void ProcessStructuredText(ParsedFileInfo info, string[] lines)
    {
        info.FileType = "StructuredText";
        info.DataCategories = new List<string> { "text", "structured" };
        
        // Find section headers (lines followed by === or ---)
        var sections = new List<string>();
        for (int i = 0; i < lines.Length - 1; i++)
        {
            var nextLine = lines[i + 1];
            if (nextLine.Length > 0 && (nextLine.All(c => c == '=' || c == ' ') || nextLine.All(c => c == '-' || c == ' ')))
            {
                if (!string.IsNullOrWhiteSpace(lines[i]))
                    sections.Add(lines[i].Trim());
            }
        }
        
        info.Structure["sections"] = sections;
        info.Structure["lineCount"] = lines.Length;
        
        info.Description = $"Structured text document with {lines.Length} lines" +
                          (sections.Count > 0 ? $" and {sections.Count} sections" : "") + ".";
        info.Priority = 4;
    }
    
    private static void ProcessPlainText(ParsedFileInfo info, string content, string[] lines)
    {
        info.FileType = "PlainText";
        info.DataCategories = new List<string> { "text" };
        
        var wordCount = content.Split(new[] { ' ', '\n', '\t', '\r' }, StringSplitOptions.RemoveEmptyEntries).Length;
        
        info.Structure["lineCount"] = lines.Length;
        info.Structure["wordCount"] = wordCount;
        
        info.Description = $"Plain text file with {lines.Length} lines and approximately {wordCount} words.";
        info.Priority = 3;
    }
    
    private static List<string> ExtractKeywordsFromText(string content)
    {
        // Extract meaningful words (3+ chars, alphabetic start, not common words)
        var commonWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "and", "for", "with", "this", "that", "from", "have", "been", 
            "will", "are", "was", "were", "has", "had", "not", "but", "can", "all"
        };
        
        var words = Regex.Matches(content, @"\b[a-zA-Z][a-zA-Z0-9_]{2,}\b")
            .Select(m => m.Value.ToLowerInvariant())
            .Where(w => !commonWords.Contains(w))
            .GroupBy(w => w)
            .OrderByDescending(g => g.Count())
            .Take(15)
            .Select(g => g.Key)
            .ToList();
        
        return words;
    }
    
    private static InferenceConfidence CalculateTextConfidence(ParsedFileInfo info)
    {
        var score = info.DetectedFormat switch
        {
            TextFormat.CSV => 0.80,
            TextFormat.TSV => 0.80,
            TextFormat.KeyValue => 0.65,
            TextFormat.Markdown => 0.60,
            TextFormat.Structured => 0.55,
            TextFormat.PlainText => 0.40,
            _ => 0.30
        };
        
        var level = score switch
        {
            >= 0.70 => ConfidenceLevel.High,
            >= 0.50 => ConfidenceLevel.Medium,
            >= 0.30 => ConfidenceLevel.Low,
            _ => ConfidenceLevel.VeryLow
        };
        
        var reasons = new List<string>
        {
            $"Detected format: {info.DetectedFormat}",
            $"File size within limit: {info.FileSizeBytes / 1024}KB < 100KB"
        };
        
        var uncertainties = new List<string>();
        
        if (info.DetectedFormat == TextFormat.PlainText)
            uncertainties.Add("Plain text format - limited structure for inference");
        
        if (info.LineCount < 5)
            uncertainties.Add("Very few lines - limited content");
        
        if (info.Keywords.Count < 5)
            uncertainties.Add("Few keywords extracted");
        
        // Boost confidence if we extracted good structure
        if (info.Structure.ContainsKey("headers") || info.Structure.ContainsKey("keys"))
        {
            score += 0.05;
            reasons.Add("Successfully extracted structured data");
        }
        
        return new InferenceConfidence
        {
            Level = level,
            Score = Math.Min(score, 0.95),
            ReasonsCertain = reasons,
            ReasonsUncertain = uncertainties,
            Recommendation = level >= ConfidenceLevel.Medium 
                ? "Usable with reasonable confidence" 
                : "Use with caution - limited structure"
        };
    }
    
    public ValidationResult Validate(ParsedFileInfo info)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        
        if (info.FileSizeBytes > MaxFileSizeBytes)
            errors.Add($"File exceeds size limit: {info.FileSizeBytes / 1024}KB > {MaxFileSizeBytes / 1024}KB. {FileFormatConstraints.TxtSizeAgreement}");
        
        if (info.LineCount < 2)
            warnings.Add("Very small file - may not provide useful context");
        
        if (info.DetectedFormat == TextFormat.PlainText)
            warnings.Add("Plain text format - structure inferred with lower confidence");
        
        if (info.Keywords.Count < 3)
            warnings.Add("Few keywords extracted - may have limited discoverability");
        
        return new ValidationResult
        {
            IsValid = errors.Count == 0,
            Errors = errors,
            Warnings = warnings
        };
    }
}



