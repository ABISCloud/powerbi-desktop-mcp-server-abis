using System;
using System.Collections.Generic;
using Xunit;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Documentation.Domain;
using PbiMcpServer.Models.Documentation.Domain;

namespace PbiMcpServer.Tests.Services.Documentation.Domain;

public class DomainInferenceServiceTests
{
    private readonly DomainInferenceService _service;

    public DomainInferenceServiceTests()
    {
        _service = new DomainInferenceService();
    }

    [Fact]
    public void InferPrimaryDomain_WithPharmaceuticalTables_ReturnsPharmaceutical()
    {
        // Arrange
        var model = CreatePharmaceuticalModel();

        // Act
        var domain = _service.InferPrimaryDomain(model);

        // Assert
        Assert.Equal("Pharmaceutical/Laboratory", domain);
    }

    [Fact]
    public void InferPrimaryDomain_WithFinanceTables_ReturnsFinance()
    {
        // Arrange
        var model = CreateFinanceModel();

        // Act
        var domain = _service.InferPrimaryDomain(model);

        // Assert
        Assert.Equal("Finance", domain);
    }

    [Fact]
    public void DetectDomainPatterns_WithLotSampleTest_ReturnsPattern()
    {
        // Arrange
        var tables = new List<Table>
        {
            CreateTable("LotTable"),
            CreateTable("SampleTable"),
            CreateTable("TestTable")
        };

        // Act
        var patterns = _service.DetectDomainPatterns(tables);

        // Assert
        Assert.NotNull(patterns);
        Assert.Contains(patterns, p => p.Contains("Lot-Sample-Test"));
    }

    [Fact]
    public void DetectDomainPatterns_WithContaminationMetrics_ReturnsPattern()
    {
        // Arrange
        var tables = new List<Table>
        {
            CreateTable("TAMCTable"),
            CreateTable("TYMCTable")
        };

        // Act
        var patterns = _service.DetectDomainPatterns(tables);

        // Assert
        Assert.NotNull(patterns);
        Assert.Contains(patterns, p => p.Contains("Contamination monitoring"));
    }

    [Fact]
    public void InferBusinessContext_WithPharmaceuticalModel_ReturnsContext()
    {
        // Arrange
        var model = CreatePharmaceuticalModel();

        // Act
        var context = _service.InferBusinessContext(model);

        // Assert
        Assert.NotNull(context);
        Assert.Contains("Power BI model", context, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DetectDomainWithConfidence_WithEnergySources_ReturnsEnergyUtilities()
    {
        // Arrange
        var model = CreateEmptyModel();
        var sources = new List<DataSourceInfo>
        {
            new("Standort", "ODBC", "CONTOSO_GRID", null, "DSN", "Odbc.DataSource") 
        };

        // Act
        var result = _service.DetectDomainWithConfidence(model, sources);

        // Assert
        Assert.Equal("energy_utilities", result.Industry);
        Assert.True(result.Confidence >= 0.20); // Confidence from source signal is 0.95 * 0.30 = 0.285
    }

    [Fact]
    public void DetectDomainWithConfidence_WithNoSignals_FallsBackToGeneric()
    {
        // Arrange
        var model = CreateEmptyModel();

        // Act
        var result = _service.DetectDomainWithConfidence(model);

        // Assert
        Assert.Equal("generic", result.Industry);
        Assert.True(result.Confidence <= 0.80);
    }

    #region Helper Methods

    private Model CreatePharmaceuticalModel()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        // Use keywords that match the DomainInferenceService patterns
        model.Tables.Add(CreateTable("Lot"));
        model.Tables.Add(CreateTable("TAMC"));
        model.Tables.Add(CreateTable("TYMC"));
        model.Tables.Add(CreateTable("TestResult"));
        
        return model;
    }

    private Model CreateEmptyModel()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        return model;
    }

    private Model CreateFinanceModel()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        // Use keywords that match the DomainInferenceService patterns
        model.Tables.Add(CreateTable("GL_Account"));
        model.Tables.Add(CreateTable("CostCenter"));
        model.Tables.Add(CreateTable("ProfitCenter"));
        model.Tables.Add(CreateTable("Journal"));
        
        return model;
    }

    private Table CreateTable(string name)
    {
        var table = new Table { Name = name };
        table.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        return table;
    }

    #endregion
}







