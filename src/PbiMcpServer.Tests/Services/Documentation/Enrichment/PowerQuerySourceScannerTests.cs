using PbiMcpServer.Contracts;
using PbiMcpServer.Models.Documentation.Enrichment;
using PbiMcpServer.Services.Documentation.Domain;
using Xunit;

namespace PbiMcpServer.Tests.Services.Documentation.Enrichment;

public class PowerQuerySourceScannerTests
{
    [Fact(Timeout = 5000)]
    public void Extract_DetectsSqlDatabase()
    {
        var config = TestConfigFactory.CreateMinimalConfig(maxMeasuresForDaxComplexity: 10, overflowPolicy: BudgetOverflowPolicy.Skip);
        var scanner = new PowerQuerySourceScanner(config);

        var metadata = new ModelMetadata
        {
            Name = "M",
            Tables = new List<TableMetadata>
            {
                new()
                {
                    Name = "T",
                    Partitions = new List<PartitionMetadata>
                    {
                        new() { Name = "P", MExpression = "let Source = Sql.Database(\"myserver\", \"mydb\") in Source" }
                    }
                }
            }
        };

        var results = scanner.Extract(metadata);

        Assert.Single(results);
        Assert.Equal("SQL Server", results[0].SourceType);
        Assert.Equal("myserver", results[0].ConnectionTarget);
        Assert.Equal("mydb", results[0].Database);
    }
}
