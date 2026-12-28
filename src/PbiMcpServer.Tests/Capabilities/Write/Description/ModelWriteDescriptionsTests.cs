using System.IO;
using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Write.Description;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Documentation;
using PbiMcpServer.Services.Write;
using PbiMcpServer.Models.Documentation.Metadata;
using Xunit;
using JsonSerializer = System.Text.Json.JsonSerializer;
using TabularDataColumn = Microsoft.AnalysisServices.Tabular.DataColumn;
using TabularMeasure = Microsoft.AnalysisServices.Tabular.Measure;
using TabularModel = Microsoft.AnalysisServices.Tabular.Model;
using TabularTable = Microsoft.AnalysisServices.Tabular.Table;

namespace PbiMcpServer.Tests.Capabilities.Write.Description;

public class ModelWriteDescriptionsTests
{
    [Fact(Timeout = 10000)]
    public async Task HandleAsync_ShouldWriteDescriptions_ForTablesColumnsAndMeasures()
    {
        // Arrange: build a minimal in-memory model with table, column, and measure
        var model = new TabularModel();
        var salesTable = new TabularTable { Name = "Sales" };
        salesTable.Columns.Add(new TabularDataColumn { Name = "Amount" });
        salesTable.Measures.Add(new TabularMeasure { Name = "Total Sales" });
        model.Tables.Add(salesTable);

        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.GetModel()).Returns(model);
        modelOps.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask).Verifiable();
        modelOps.Setup(m => m.EnsureConnected()).Verifiable();
        modelOps.Setup(m => m.RefreshModel()).Verifiable();

        // Create a real DescriptionsPersistence with a real AutodocOutputDirectoryService
        var descriptionsPersistence = new DescriptionsPersistence(new AutodocOutputDirectoryService());

        var capability = new ModelWriteDescriptions(
            modelOps.Object,
            new Mock<TomConnectionManager>(MockBehavior.Loose).Object,
            descriptionsPersistence,
            logger: null);

        var payload = """
        {
          "confirm": true,
          "overwriteExisting": true,
          "tables": [
            { "tableName": "Sales", "description": "Sales fact table with transaction-level detail." }
          ],
          "columns": [
            { "tableName": "Sales", "columnName": "Amount", "description": "Monetary amount for each transaction including taxes." }
          ],
          "measures": [
            { "tableName": "Sales", "measureName": "Total Sales", "description": "Aggregated total sales across all transactions." }
          ]
        }
        """;

        var parameters = JsonDocument.Parse(payload).RootElement;

        // Act
        var response = await capability.HandleAsync(parameters);
        var responseJson = JsonDocument.Parse(JsonSerializer.Serialize(response)).RootElement;

        // Assert: descriptions were written and persisted
        Assert.True(responseJson.GetProperty("success").GetBoolean());
        Assert.Equal("Sales fact table with transaction-level detail.", salesTable.Description);
        Assert.Equal("Monetary amount for each transaction including taxes.", salesTable.Columns["Amount"].Description);
        Assert.Equal("Aggregated total sales across all transactions.", salesTable.Measures["Total Sales"].Description);

        var results = responseJson.GetProperty("results");
        Assert.Equal(1, results.GetProperty("tablesUpdated").GetInt32());
        Assert.Equal(1, results.GetProperty("columnsUpdated").GetInt32());
        Assert.Equal(1, results.GetProperty("measuresUpdated").GetInt32());
        Assert.Equal(3, results.GetProperty("totalUpdated").GetInt32());

        modelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        modelOps.Verify(m => m.EnsureConnected(), Times.Once);
        // RefreshModel() must NOT be called explicitly by this capability: it unconditionally clears
        // IModelOperations' cached Model reference, which was the prime suspect for why this tool's
        // writes were observed to survive transaction_rollback when every other write tool's did not (see
        // MCP_LIVE_MODEL_AUDIT.md, finding H3). SaveChangesAsync() already handles refresh/reconnect
        // internally where the real (non-mocked) implementation needs it.
        modelOps.Verify(m => m.RefreshModel(), Times.Never);
    }

    [Fact(Timeout = 10000)]
    public async Task HandleAsync_ShouldRequestConfirmation_WhenConfirmMissing()
    {
        // Arrange
        var modelOps = new Mock<IModelOperations>();
        modelOps.Setup(m => m.GetModel()).Returns(new TabularModel());
        // Create a real DescriptionsPersistence with a real AutodocOutputDirectoryService
        var descriptionsPersistence = new DescriptionsPersistence(new AutodocOutputDirectoryService());

        var capability = new ModelWriteDescriptions(
            modelOps.Object,
            new Mock<TomConnectionManager>(MockBehavior.Loose).Object,
            descriptionsPersistence,
            logger: null);

        var payload = """
        {
          "tables": [
            { "tableName": "Sales", "description": "A valid description over 20 characters." }
          ]
        }
        """;

        var parameters = JsonDocument.Parse(payload).RootElement;

        // Act
        var response = await capability.HandleAsync(parameters);
        var responseJson = JsonDocument.Parse(JsonSerializer.Serialize(response)).RootElement;

        // Assert
        Assert.False(responseJson.GetProperty("success").GetBoolean());
        Assert.True(responseJson.GetProperty("requiresConfirmation").GetBoolean());
        modelOps.Verify(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }
}

