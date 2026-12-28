using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PbiMcpServer.Services.Reporting.Pbir;

/// <summary>JSON settings for reading PBIR files and writing the converted report.</summary>
internal static class PbirJson
{
    // Formatting expressions can nest deeper than the default limit of 64.
    private const int MaxDepth = 256;

    private static readonly JsonDocumentOptions ReadOptions = new() { MaxDepth = MaxDepth, AllowDuplicateProperties = false };

    // Relaxed escaping keeps names such as "Umsatz für März" readable in the file.
    private static readonly JsonSerializerOptions Compact = new()
    {
        MaxDepth = MaxDepth,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonSerializerOptions Indented = new(Compact) { WriteIndented = true, NewLine = "\n" };

    public static JsonNode? Parse(string text) => JsonNode.Parse(text, documentOptions: ReadOptions);

    /// <summary>Compact form, the way Power BI stores config and filters inside report.json.</summary>
    public static string ToCompactString(JsonNode node) => node.ToJsonString(Compact);

    /// <summary>Same input, same text: a repeated conversion gives no diff.</summary>
    public static string ToFileString(JsonNode node) => node.ToJsonString(Indented) + "\n";
}
