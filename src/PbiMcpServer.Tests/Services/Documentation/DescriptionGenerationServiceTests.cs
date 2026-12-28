using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Documentation;
using Xunit;

namespace PbiMcpServer.Tests.Services.Documentation;

public class DescriptionGenerationServiceTests
{
    [Fact(Timeout = 5000)]
    public void GenerateMissingDescriptions_ShouldGenerateExpectedDescriptions_FromPatterns()
    {
        // Arrange: minimal in-memory model
        var model = new Model();

        var dimCustomer = new Table { Name = "dim_Customer" };
        dimCustomer.Columns.Add(new DataColumn { Name = "Customer_ID", DataType = DataType.Int64 });
        model.Tables.Add(dimCustomer);

        var factSales = new Table { Name = "txn_Sales" };
        factSales.Columns.Add(new DataColumn { Name = "Sales_ID", DataType = DataType.Int64 });
        factSales.Columns.Add(new DataColumn { Name = "Customer_ID", DataType = DataType.Int64 });
        factSales.Columns.Add(new DataColumn { Name = "Amount", DataType = DataType.Double });
        factSales.Measures.Add(new Measure { Name = "Total Sales", Expression = "SUM(txn_Sales[Amount])" });
        model.Tables.Add(factSales);

        // Relationship for table description context
        model.Relationships.Add(new SingleColumnRelationship
        {
            Name = "Sales_Customer",
            FromColumn = (DataColumn)factSales.Columns["Customer_ID"],
            ToColumn = (DataColumn)dimCustomer.Columns["Customer_ID"]
        });

        var svc = new DescriptionGenerationService(logger: null);
        var coverage = svc.CalculateCoverage(model);

        // Act
        var generated = svc.GenerateMissingDescriptions(model, coverage, coverageThreshold: 50);

        // Assert: table description (fact table pattern + related dimension)
        Assert.Contains(generated.Tables, t =>
            t.TableName == "txn_Sales" &&
            t.Description.StartsWith("Fact table containing transactional sales data", StringComparison.Ordinal) &&
            t.Description.Contains("Customer", StringComparison.Ordinal));

        // Assert: column description (foreign key pattern)
        Assert.Contains(generated.Columns, c =>
            c.TableName == "txn_Sales" &&
            c.ColumnName == "Customer_ID" &&
            c.Description == "Foreign key reference to Customer dimension.");

        // Assert: measure description (SUM pattern)
        Assert.Contains(generated.Measures, m =>
            m.TableName == "txn_Sales" &&
            m.MeasureName == "Total Sales" &&
            m.Description == "Aggregated total of amount values.");

        // Assert: agent action payload is ready for write-back tool
        var action = svc.CreateAgentActionPayload(generated);
        Assert.Equal("write_model_descriptions", action.Tool);
        Assert.True(action.Params.Confirm);
        Assert.False(action.Params.OverwriteExisting);
        Assert.Contains(action.Params.Tables, t => t.TableName == "txn_Sales");
        Assert.Contains(action.Params.Columns, c => c.TableName == "txn_Sales" && c.ColumnName == "Customer_ID");
        Assert.Contains(action.Params.Measures, m => m.TableName == "txn_Sales" && m.MeasureName == "Total Sales");
    }
}


