using System.Threading.Tasks;
using PbiMcpServer.Models.BestPractices;
using PbiMcpServer.Services.BestPractices;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Enrichment;
using PbiMcpServer.Services.Documentation.Metadata;
using Xunit;

namespace PbiMcpServer.Tests.Services;

public class EmbeddedResourceLoadingTests
{
    [Fact]
    public void AutodocEnrichmentConfigLoader_LoadsEmbedded()
    {
        var loader = new AutodocEnrichmentConfigLoader();
        var config = loader.LoadAndValidateEmbedded();

        Assert.NotNull(config);
        Assert.False(string.IsNullOrWhiteSpace(config.Version));
        Assert.NotNull(config.Connectors);
    }

    [Fact]
    public void BusinessMetadataProvider_LoadsEmbedded()
    {
        // The dictionary ships empty: it must load without an error and know no table.
        var provider = new BusinessMetadataProvider();

        Assert.Null(provider.LoadError);
        Assert.Null(provider.GetTableMetadata("Sales"));
    }

    [Fact]
    public void DomainDocumentationLoader_LoadsEmbedded()
    {
        var config = DomainDocumentationLoader.LoadConfiguration();

        Assert.NotNull(config);
        Assert.NotEmpty(config.Domains);
    }

    [Fact]
    public async Task MCodeContextAnalyzer_LoadsEmbeddedRulesAndAppliesMatch()
    {
        var analyzer = new MCodeContextAnalyzer();
        var detection = new TableTypeDetectionResult
        {
            TableType = TableType.Dimension,
            Reasons = new() { "test" }
        };

        var issues = await analyzer.AnalyzeAsync(
            tableName: "DimTest",
            mCode: "let Source = Table.Distinct(#table({\"A\"},{}) ) in Source",
            detection: detection);

        Assert.NotEmpty(issues);
        Assert.Contains(issues, i => i.Issue.Contains("dimension-dedup-pattern", System.StringComparison.OrdinalIgnoreCase));
    }
}
