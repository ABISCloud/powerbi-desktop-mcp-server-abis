using Json.Schema;
using PbiMcpServer.Infrastructure.Resources;

namespace PbiMcpServer.Services.ThemeValidation;

/// <summary>
/// Loads and caches the embedded Power BI report theme schema.
/// Throws explicit errors when the schema resource is missing or invalid.
/// </summary>
public static class ThemeSchemaLoader
{
    public const string EmbeddedSchemaName = "PbiMcpServer.Assets.Schemas.reportThemeSchema-2.153.json";
    public const string SchemaVersion = "2.153";

    private static readonly Lazy<JsonSchema> CachedSchema = new(LoadSchema, true);

    public static JsonSchema GetSchema() => CachedSchema.Value;

    private static JsonSchema LoadSchema()
    {
        using var stream = EmbeddedJson.OpenRequired(EmbeddedSchemaName);
        using var reader = new StreamReader(stream);
        var schemaText = reader.ReadToEnd();

        if (string.IsNullOrWhiteSpace(schemaText))
            throw new InvalidOperationException($"Embedded schema '{EmbeddedSchemaName}' is empty.");

        try
        {
            return JsonSchema.FromText(schemaText);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Failed to parse embedded theme schema '{EmbeddedSchemaName}': {ex.Message}", ex);
        }
    }
}
