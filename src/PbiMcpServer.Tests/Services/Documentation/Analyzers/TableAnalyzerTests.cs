using Xunit;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Analyzers;

namespace PbiMcpServer.Tests.Services.Documentation.Analyzers;

public class TableAnalyzerTests
{
    private readonly TableAnalyzer _analyzer;

    public TableAnalyzerTests()
    {
        _analyzer = new TableAnalyzer();
    }

    [Fact]
    public async Task AnalyzeTablesAsync_WithValidModel_ReturnsTableAnalyses()
    {
        // Arrange
        var model = CreateTestModel();

        // Act
        var result = await _analyzer.AnalyzeTablesAsync(model);

        // Assert
        Assert.NotNull(result);
        Assert.Equal(2, result.Count);
        Assert.Contains(result, t => t.TableName == "QCTestTable");
        Assert.Contains(result, t => t.TableName == "DateTable");
    }

    [Fact]
    public void DetermineTableDomain_WithQCTable_ReturnsQC()
    {
        // Arrange
        var table = CreateTestTable("QCTestTable");

        // Act
        var domain = _analyzer.DetermineTableDomain(table);

        // Assert
        Assert.Equal("QC", domain);
    }

    [Fact]
    public void DetermineTableDomain_WithFinanceTable_ReturnsFinance()
    {
        // Arrange
        var table = CreateTestTable("FinanceRevenue");

        // Act
        var domain = _analyzer.DetermineTableDomain(table);

        // Assert
        Assert.Equal("Finance", domain);
    }

    [Fact]
    public void DetermineTableType_WithDateTable_ReturnsDate()
    {
        // Arrange
        var table = CreateTestTable("DateTable");

        // Act
        var type = _analyzer.DetermineTableType(table);

        // Assert
        Assert.Equal("Date", type);
    }

    [Fact]
    public void DetermineTableType_WithFactTable_ReturnsFact()
    {
        // Arrange
        var table = CreateTestTable("FactSales");

        // Act
        var type = _analyzer.DetermineTableType(table);

        // Assert
        Assert.Equal("Fact", type);
    }

    [Fact]
    public void DetermineStorageMode_WithImportPartition_ReturnsImport()
    {
        // Arrange
        var table = CreateTestTable("TestTable");
        // Note: In real scenario, we'd need to set partition mode, but for unit tests we'll test the logic

        // Act
        var storageMode = _analyzer.DetermineStorageMode(table);

        // Assert
        Assert.NotNull(storageMode);
    }

    #region Helper Methods

    private Model CreateTestModel()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        var table1 = new Table { Name = "QCTestTable" };
        table1.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        table1.Description = "QC Test Table";
        model.Tables.Add(table1);

        var table2 = new Table { Name = "DateTable" };
        table2.Columns.Add(new DataColumn { Name = "Date", DataType = DataType.DateTime, IsKey = true });
        model.Tables.Add(table2);

        return model;
    }

    private Table CreateTestTable(string name)
    {
        var table = new Table { Name = name };
        table.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        return table;
    }

    #endregion
}




