using System.Reflection;
using System.Text.Json;

namespace PbiMcpServer.Infrastructure.Resources;

/// <summary>
/// Utility to load embedded JSON resources with strict, explicit failures.
/// </summary>
internal static class EmbeddedJson
{
    private static readonly JsonSerializerOptions DefaultOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip
    };

    /// <summary>
    /// Opens an embedded resource stream or throws if missing.
    /// </summary>
    public static Stream OpenRequired(string logicalName)
    {
        var assembly = Assembly.GetExecutingAssembly();
        var stream = assembly.GetManifestResourceStream(logicalName);
        if (stream == null)
        {
            throw new InvalidOperationException(
                $"Embedded resource '{logicalName}' was not found in assembly '{assembly.GetName().Name}'.");
        }

        return stream;
    }

    /// <summary>
    /// Deserializes an embedded JSON resource to the requested type with strict error handling.
    /// </summary>
    public static T DeserializeRequired<T>(string logicalName, JsonSerializerOptions? options = null)
    {
        using var stream = OpenRequired(logicalName);

        try
        {
            var result = JsonSerializer.Deserialize<T>(stream, options ?? DefaultOptions);
            if (result == null)
            {
                throw new InvalidOperationException(
                    $"Embedded JSON resource '{logicalName}' deserialized to null.");
            }

            return result;
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException(
                $"Failed to parse embedded JSON resource '{logicalName}': {ex.Message}", ex);
        }
    }
}
