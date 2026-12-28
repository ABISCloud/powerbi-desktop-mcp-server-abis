using System.Text.Json;
using System.Text.Json.Serialization;
using PbiMcpServer.Infrastructure.Resources;
using PbiMcpServer.Models.Documentation.Enrichment;

namespace PbiMcpServer.Services.Documentation.Enrichment;

public sealed class AutodocEnrichmentConfigLoader
{
    private const string EmbeddedResourceName = "PbiMcpServer.Assets.Metadata.autodoc_enrichment_config.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public AutodocEnrichmentConfig LoadAndValidate(string configPath)
    {
        throw new InvalidOperationException(
            "File path loading for AutoDoc enrichment config is disabled. Use LoadAndValidateEmbedded() instead.");
    }

    public AutodocEnrichmentConfig LoadAndValidateEmbedded()
    {
        var config = EmbeddedJson.DeserializeRequired<AutodocEnrichmentConfig>(EmbeddedResourceName, JsonOptions);
        config.ValidateOrThrow();
        return config;
    }
}
