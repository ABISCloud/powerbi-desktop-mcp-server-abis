using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Parses markdown into sections and provides on-demand access to section content.
/// </summary>
public class SectionExtractor
{
    private static readonly Regex HeaderRegex = new(@"^#{1,6}\s+(.*)$", RegexOptions.Compiled);

    public SectionManifest Parse(string markdown, string documentId = "main")
    {
        if (string.IsNullOrWhiteSpace(markdown))
            throw new InvalidOperationException("Markdown content is empty. Cannot build section manifest.");

        var lines = SplitLines(markdown);
        var entries = new List<SectionEntry>();

        long byteOffset = 0;
        var utf8 = Encoding.UTF8;

        SectionEntry? current = null;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            var match = HeaderRegex.Match(line);

            if (match.Success)
            {
                // Close previous section
                if (current != null)
                {
                    current.EndLine = i;
                    current.EndByte = byteOffset;
                    entries.Add(current);
                }

                var headerText = match.Groups[1].Value.Trim();
                current = new SectionEntry
                {
                    Id = Slugify(headerText),
                    Name = headerText,
                    StartLine = i + 1,
                    StartByte = byteOffset,
                    DocumentId = documentId
                };
            }

            byteOffset += utf8.GetByteCount(line) + 1; // +1 for the newline that was split
        }

        // Close last section
        if (current != null)
        {
            current.EndLine = lines.Count;
            current.EndByte = byteOffset;
            entries.Add(current);
        }

        return new SectionManifest
        {
            DocumentId = documentId,
            TotalBytes = byteOffset,
            Sections = entries
        };
    }

    public string GetSectionContent(string markdown, string sectionId, string documentId = "main")
    {
        var manifest = Parse(markdown, documentId);
        var section = manifest.Sections.FirstOrDefault(s =>
            string.Equals(s.Id, sectionId, StringComparison.OrdinalIgnoreCase));

        if (section == null)
            throw new InvalidOperationException($"Section '{sectionId}' was not found in document '{documentId}'.");

        var lines = SplitLines(markdown);
        var slice = lines.Skip(section.StartLine - 1).Take(section.EndLine - section.StartLine);
        return string.Join('\n', slice);
    }

    public SectionManifest ParseFromFile(string path, string documentId = "main")
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Markdown file not found: {path}");

        var markdown = File.ReadAllText(path);
        return Parse(markdown, documentId);
    }

    public string GetSectionContentFromFile(string path, string sectionId, string documentId = "main")
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Markdown file not found: {path}");

        var markdown = File.ReadAllText(path);
        return GetSectionContent(markdown, sectionId, documentId);
    }

    private static List<string> SplitLines(string markdown)
    {
        return markdown.Replace("\r\n", "\n").Split('\n').ToList();
    }

    private static string Slugify(string text)
    {
        var cleaned = new string(text
            .ToLowerInvariant()
            .Select(ch => char.IsLetterOrDigit(ch) ? ch : ' ')
            .ToArray());

        var collapsed = Regex.Replace(cleaned, @"\s+", "_").Trim('_');
        return string.IsNullOrWhiteSpace(collapsed) ? "section" : collapsed;
    }
}

/// <summary>
/// Simple cache for the latest generated autodoc artifacts for resource retrieval.
/// </summary>
public static class SectionCache
{
    private static readonly object Sync = new();
    private static Dictionary<string, string>? _documentPaths;
    private static List<SectionManifest>? _manifests;
    private static DateTime? _generatedAt;

    public static void Update(Dictionary<string, string> documentPaths, List<SectionManifest> manifests, DateTime generatedAt)
    {
        if (documentPaths == null || documentPaths.Count == 0)
            throw new InvalidOperationException("At least one markdown path is required to update section cache.");
        if (manifests == null || manifests.Count == 0)
            throw new InvalidOperationException("At least one section manifest is required to update section cache.");

        lock (Sync)
        {
            _documentPaths = new Dictionary<string, string>(documentPaths, StringComparer.OrdinalIgnoreCase);
            _manifests = manifests;
            _generatedAt = generatedAt;
        }
    }

    public static bool HasDocument
    {
        get
        {
            lock (Sync)
            {
                return _documentPaths != null && _documentPaths.Count > 0 && _manifests != null;
            }
        }
    }

    public static (Dictionary<string, string> documentPaths, List<SectionManifest> manifests, DateTime? generatedAt) Get()
    {
        lock (Sync)
        {
            if (_documentPaths == null || _documentPaths.Count == 0 || _manifests == null)
                throw new InvalidOperationException("No autodoc content is available in the cache.");

            return (_documentPaths, _manifests, _generatedAt);
        }
    }

    public static string GetPath(string documentId = "main")
    {
        lock (Sync)
        {
            if (_documentPaths == null || _documentPaths.Count == 0)
                throw new InvalidOperationException("No autodoc document paths are available in the cache.");

            if (!_documentPaths.TryGetValue(documentId, out var path))
                throw new InvalidOperationException($"Document '{documentId}' is not available in the cache.");

            return path;
        }
    }
}

