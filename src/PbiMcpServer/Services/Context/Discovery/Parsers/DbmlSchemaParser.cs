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
/// Parser for DBML (Database Markup Language) files.
/// DBML is well-structured and easy to parse reliably.
/// Provides HIGH confidence (85%+) for schema extraction.
/// </summary>
public class DbmlSchemaParser : IFileFormatParser
{
    public IReadOnlyList<string> SupportedExtensions => new[] { ".dbml", ".txt" };
    public int Priority => 90; // High priority (check before generic TXT)
    public long MaxFileSizeBytes => FileFormatConstraints.DbmlMaxSizeBytes; // 100KB (user agreement)
    
    // DBML regex patterns
    private static readonly Regex TablePattern = new(
        @"Table\s+(\""[^\""]+\""|[A-Za-z0-9_.]+)\s*\{([^}]+)\}",
        RegexOptions.Compiled | RegexOptions.Singleline);
    
    private static readonly Regex ColumnPattern = new(
        @"^\s*(\""[^\""]+\""|[A-Za-z0-9_]+)\s+([A-Za-z0-9_]+(?:\([^\)]*\))?)(?:\s*\[([^\]]*)\])?",
        RegexOptions.Compiled);
    
    private static readonly Regex RefPattern = new(
        @"Ref:?\s+(\""[^\""]+\""|[A-Za-z0-9_.]+)\.(\""[^\""]+\""|[A-Za-z0-9_]+)\s*([<>\-])\s*(\""[^\""]+\""|[A-Za-z0-9_.]+)\.(\""[^\""]+\""|[A-Za-z0-9_]+)",
        RegexOptions.Compiled);
    
    public bool CanParse(string filePath, string? contentPreview = null)
    {
        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        
        // Always parse .dbml files
        if (ext == ".dbml")
            return true;
        
        // For .txt files, check content for DBML patterns
        if (ext == ".txt")
        {
            if (contentPreview != null)
            {
                return IsDbmlContent(contentPreview);
            }
            
            // Read first 2KB to check for DBML patterns
            if (File.Exists(filePath))
            {
                try
                {
                    using var reader = new StreamReader(filePath);
                    var buffer = new char[2048];
                    var read = reader.Read(buffer, 0, buffer.Length);
                    var content = new string(buffer, 0, read);
                    return IsDbmlContent(content);
                }
                catch
                {
                    return false;
                }
            }
        }
        
        return false;
    }
    
    private static bool IsDbmlContent(string content)
    {
        // DBML detection: must have "Table" keyword and braces
        return content.Contains("Table ", StringComparison.OrdinalIgnoreCase) &&
               content.Contains("{") &&
               content.Contains("}");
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
                FileFormat = "DBML",
                IsValid = false,
                ValidationWarnings = { 
                    $"DBML/TXT file too large: {fileInfo.Length / 1024}KB (max: {MaxFileSizeBytes / 1024}KB). " +
                    FileFormatConstraints.TxtSizeAgreement
                }
            };
        }
        
        var content = await File.ReadAllTextAsync(filePath, cancellationToken);
        
        var info = new ParsedFileInfo
        {
            FileName = Path.GetFileName(filePath),
            FullPath = filePath,
            FileFormat = "DBML",
            FileType = "Schema",
            FileSizeBytes = fileInfo.Length,
            LastModified = fileInfo.LastWriteTimeUtc,
            LineCount = content.Split('\n').Length,
            DetectedFormat = TextFormat.DBML,
            IsValid = true
        };
        
        // Parse tables
        info.Tables = new List<DbmlTable>();
        var tableMatches = TablePattern.Matches(content);
        
        foreach (Match tableMatch in tableMatches)
        {
            var tableName = Unquote(tableMatch.Groups[1].Value);
            var tableBody = tableMatch.Groups[2].Value;
            
            var table = new DbmlTable
            {
                Name = tableName,
                Columns = new List<DbmlColumn>()
            };
            
            // Parse columns
            var columnLines = tableBody.Split('\n')
                .Select(l => l.Trim())
                .Where(l => !string.IsNullOrEmpty(l) && !l.StartsWith("//") && !l.StartsWith("Note:"));
            
            foreach (var line in columnLines)
            {
                var columnMatch = ColumnPattern.Match(line);
                if (columnMatch.Success)
                {
                    var attributes = columnMatch.Groups[3].Value ?? "";
                    var column = new DbmlColumn
                    {
                        Name = Unquote(columnMatch.Groups[1].Value),
                        DataType = columnMatch.Groups[2].Value,
                        IsPrimaryKey = attributes.Contains("pk", StringComparison.OrdinalIgnoreCase),
                        IsNullable = !attributes.Contains("not null", StringComparison.OrdinalIgnoreCase)
                    };
                    table.Columns.Add(column);
                }
            }
            
            info.Tables.Add(table);
        }
        
        // Parse relationships
        info.Relationships = new List<DbmlRelationship>();
        var refMatches = RefPattern.Matches(content);
        
        foreach (Match refMatch in refMatches)
        {
            var relationship = new DbmlRelationship
            {
                FromTable = Unquote(refMatch.Groups[1].Value),
                FromColumn = Unquote(refMatch.Groups[2].Value),
                ToTable = Unquote(refMatch.Groups[4].Value),
                ToColumn = Unquote(refMatch.Groups[5].Value),
                Cardinality = refMatch.Groups[3].Value switch
                {
                    ">" => "many-to-one",
                    "<" => "one-to-many",
                    "-" => "one-to-one",
                    _ => "unknown"
                }
            };
            info.Relationships.Add(relationship);
        }
        
        // Store structure info
        info.Structure["tableCount"] = info.Tables.Count;
        info.Structure["relationshipCount"] = info.Relationships.Count;
        info.Structure["totalColumns"] = info.Tables.Sum(t => t.Columns.Count);
        
        // Infer categories - DBML is always about schema/structure
        info.DataCategories = new List<string> { "schema", "tables", "columns", "relationships", "lineage" };
        
        // Generate keywords
        info.Keywords = new List<string> { "schema", "model", "table", "column", "relationship", "dbml", "structure" };
        info.Keywords.AddRange(info.Tables.Select(t => t.Name.ToLowerInvariant()));
        
        // Add column names that look meaningful (not just "id")
        var meaningfulColumns = info.Tables
            .SelectMany(t => t.Columns)
            .Where(c => c.Name.Length > 3 && !c.Name.Equals("id", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Name.ToLowerInvariant());
        info.Keywords.AddRange(meaningfulColumns);
        info.Keywords = info.Keywords.Distinct().ToList();
        
        // High priority for schema information
        info.Priority = 8;
        
        // Generate description
        info.Description = $"DBML schema with {info.Tables.Count} tables, " +
                          $"{info.Tables.Sum(t => t.Columns.Count)} columns, " +
                          $"and {info.Relationships.Count} relationships. " +
                          $"Tables: {string.Join(", ", info.Tables.Take(5).Select(t => t.Name))}" +
                          (info.Tables.Count > 5 ? "..." : "");
        
        // High confidence for DBML (well-structured)
        info.Confidence = new InferenceConfidence
        {
            Level = ConfidenceLevel.High,
            Score = 0.85,
            ReasonsCertain = new List<string>
            {
                "DBML format detected and parsed",
                $"Successfully extracted {info.Tables.Count} tables",
                $"Found {info.Relationships.Count} relationships",
                "Well-structured schema format"
            },
            ReasonsUncertain = new List<string>(),
            Recommendation = "Reliable - well-structured DBML format"
        };
        
        // Boost confidence if we found good data
        if (info.Tables.Count > 0 && info.Tables.All(t => t.Columns.Count > 0))
        {
            info.Confidence.Score = 0.90;
            info.Confidence.Level = ConfidenceLevel.VeryHigh;
            info.Confidence.ReasonsCertain.Add("All tables have columns defined");
        }
        
        return info;
    }
    
    public ValidationResult Validate(ParsedFileInfo info)
    {
        var errors = new List<string>();
        var warnings = new List<string>();
        
        if (info.Tables == null || info.Tables.Count == 0)
            warnings.Add("No tables found in DBML file");
        
        if (info.FileSizeBytes > MaxFileSizeBytes)
            errors.Add($"File exceeds size limit: {info.FileSizeBytes / 1024}KB > {MaxFileSizeBytes / 1024}KB");
        
        // Check for tables without columns
        if (info.Tables != null)
        {
            var emptyTables = info.Tables.Where(t => t.Columns.Count == 0).ToList();
            if (emptyTables.Any())
            {
                warnings.Add($"Tables without columns: {string.Join(", ", emptyTables.Select(t => t.Name))}");
            }
        }
        
        // Check for orphan relationships
        if (info.Tables != null && info.Relationships != null)
        {
            var tableNames = info.Tables.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var rel in info.Relationships)
            {
                if (!tableNames.Contains(rel.FromTable))
                    warnings.Add($"Relationship references unknown table: {rel.FromTable}");
                if (!tableNames.Contains(rel.ToTable))
                    warnings.Add($"Relationship references unknown table: {rel.ToTable}");
            }
        }
        
        return new ValidationResult
        {
            IsValid = errors.Count == 0,
            Errors = errors,
            Warnings = warnings
        };
    }

    private static string Unquote(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        return value.StartsWith("\"") && value.EndsWith("\"")
            ? value.Substring(1, value.Length - 2)
            : value;
    }
}



