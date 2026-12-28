using System.Collections.Generic;

namespace PbiMcpServer.Models.Documentation;

/// <summary>
/// Describes the sections available within a generated markdown document.
/// </summary>
public class SectionManifest
{
    /// <summary>
    /// Total size of the document in bytes.
    /// </summary>
    public long TotalBytes { get; set; }

    /// <summary>
    /// Sections detected in the document.
    /// </summary>
    public List<SectionEntry> Sections { get; set; } = new();

    /// <summary>
    /// Optional identifier for the document (e.g., main, executive, technical).
    /// </summary>
    public string DocumentId { get; set; } = "main";
}

/// <summary>
/// Represents a single section within a markdown document.
/// </summary>
public class SectionEntry
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public int StartLine { get; set; }
    public int EndLine { get; set; }
    public long StartByte { get; set; }
    public long EndByte { get; set; }
    public string DocumentId { get; set; } = "main";

    public long ByteLength => EndByte - StartByte;
}







