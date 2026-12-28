using System.Text;
using PbiMcpServer.Services.Documentation.Enrichment;
using Xunit;

namespace PbiMcpServer.Tests.Services.Documentation.Enrichment;

public class AutodocEnrichmentConfigLoaderTests
{
    [Fact(Timeout = 5000)]
    public void LoadAndValidate_Throws_WhenPathLoadingDisabled()
    {
        var loader = new AutodocEnrichmentConfigLoader();
        var ex = Assert.Throws<InvalidOperationException>(() => loader.LoadAndValidate("some-path.json"));
        Assert.Contains("disabled", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
