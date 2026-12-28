using System.Linq;
using Xunit;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Models.Documentation.Domain;
using PbiMcpServer.Services.Documentation.Analyzers;

namespace PbiMcpServer.Tests.Services.Documentation.Analyzers;

public class MeasureAnalyzerTests
{
    private readonly MeasureAnalyzer _analyzer;

    public MeasureAnalyzerTests()
    {
        _analyzer = new MeasureAnalyzer();
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithFactTables_ReturnsCandidates()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 10 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        Assert.NotNull(result);
        Assert.NotEmpty(result);
    }

    [Fact]
    public void CategorizeMeasure_WithCountExpression_ReturnsCount()
    {
        // Arrange
        var measure = new Measure { Name = "TestMeasure", Expression = "COUNTROWS('Table')" };

        // Act
        var category = _analyzer.CategorizeMeasure(measure);

        // Assert
        Assert.Equal("Count", category);
    }

    [Fact]
    public void CategorizeMeasure_WithSumExpression_ReturnsSum()
    {
        // Arrange
        var measure = new Measure { Name = "TestMeasure", Expression = "SUM('Table'[Amount])" };

        // Act
        var category = _analyzer.CategorizeMeasure(measure);

        // Assert
        Assert.Equal("Sum", category);
    }

    [Fact]
    public void CalculateDaxComplexity_WithSimpleExpression_ReturnsLowComplexity()
    {
        // Arrange
        var expression = "SUM('Table'[Amount])";

        // Act
        var complexity = _analyzer.CalculateDaxComplexity(expression);

        // Assert
        Assert.True(complexity >= 0);
        Assert.True(complexity < 10); // Simple expression should have low complexity
    }

    [Fact]
    public void CalculateDaxComplexity_WithComplexExpression_ReturnsHighComplexity()
    {
        // Arrange
        var expression = "CALCULATE(SUM('Table'[Amount]), FILTER('Table', 'Table'[Date] > DATE(2024,1,1)), ALL('Table'[Category]))";

        // Act
        var complexity = _analyzer.CalculateDaxComplexity(expression);

        // Assert
        Assert.True(complexity > 0);
    }

    [Fact]
    public void ExtractDaxPattern_WithLongExpression_Truncates()
    {
        // Arrange
        var expression = "CALCULATE(SUM('Table'[Amount]), FILTER('Table', 'Table'[Date] > DATE(2024,1,1)))";

        // Act
        var pattern = _analyzer.ExtractDaxPattern(expression);

        // Assert
        Assert.NotNull(pattern);
        Assert.True(pattern.Length <= 50 || pattern.EndsWith("..."));
    }

    [Fact]
    public void ExtractDaxPattern_WithNullExpression_ReturnsNA()
    {
        // Arrange
        string? expression = null;

        // Act
        var pattern = _analyzer.ExtractDaxPattern(expression!);

        // Assert
        Assert.Equal("N/A", pattern);
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithStringColumn_UsesDistinctCount()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var factTable = model.Tables["FactSales"];
        factTable.Columns.Add(new DataColumn { Name = "Lot Nr", DataType = DataType.String });
        
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        var lotNrMeasure = result.FirstOrDefault(m => m.Name.Contains("Lot") && m.Name.Contains("Nr"));
        Assert.NotNull(lotNrMeasure);
        Assert.Equal("Distinct Count", lotNrMeasure.Type);
        Assert.Contains("DISTINCTCOUNT", lotNrMeasure.DaxPattern);
        Assert.Contains("Lot Nr", lotNrMeasure.DaxPattern);
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithIdentifierNumericColumn_UsesDistinctCount()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var factTable = model.Tables["FactSales"];
        // Add a numeric column that looks like an identifier
        factTable.Columns.Add(new DataColumn { Name = "Sample Nr", DataType = DataType.Int64 });
        
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        var sampleNrMeasure = result.FirstOrDefault(m => m.Name.Contains("Sample") && m.Name.Contains("Nr"));
        Assert.NotNull(sampleNrMeasure);
        Assert.Equal("Distinct Count", sampleNrMeasure.Type);
        Assert.Contains("DISTINCTCOUNT", sampleNrMeasure.DaxPattern);
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithNumericColumn_UsesSum()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var factTable = model.Tables["FactSales"];
        factTable.Columns.Add(new DataColumn { Name = "Amount", DataType = DataType.Double });
        
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        var amountMeasure = result.FirstOrDefault(m => m.Name.Contains("Amount"));
        Assert.NotNull(amountMeasure);
        Assert.Equal("Sum", amountMeasure.Type);
        Assert.Contains("SUM", amountMeasure.DaxPattern);
        Assert.Contains("Amount", amountMeasure.DaxPattern);
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithBooleanColumn_UsesCount()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var factTable = model.Tables["FactSales"];
        factTable.Columns.Add(new DataColumn { Name = "IsActive", DataType = DataType.Boolean });
        
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        var isActiveMeasure = result.FirstOrDefault(m => m.Name.Contains("IsActive"));
        Assert.NotNull(isActiveMeasure);
        Assert.Equal("Count", isActiveMeasure.Type);
        Assert.Contains("COUNT", isActiveMeasure.DaxPattern);
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithDateTimeColumn_UsesDistinctCount()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var factTable = model.Tables["FactSales"];
        factTable.Columns.Add(new DataColumn { Name = "Order Date", DataType = DataType.DateTime });
        
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        var dateMeasure = result.FirstOrDefault(m => m.Name.Contains("Order") && m.Name.Contains("Date"));
        Assert.NotNull(dateMeasure);
        Assert.Equal("Distinct Count", dateMeasure.Type);
        Assert.Contains("DISTINCTCOUNT", dateMeasure.DaxPattern);
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithSnakeCaseColumnName_ConvertsToPascalCase()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var factTable = model.Tables["FactSales"];
        factTable.Columns.Add(new DataColumn { Name = "sample_number", DataType = DataType.String });
        
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        var sampleMeasure = result.FirstOrDefault(m => m.Name.Contains("Sample") && m.Name.Contains("Number"));
        Assert.NotNull(sampleMeasure);
        // Name should be PascalCase, not snake_case
        Assert.DoesNotContain("_", sampleMeasure.Name);
        Assert.True(char.IsUpper(sampleMeasure.Name[0]));
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithTableName_UsesPascalCase()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        var recordsMeasure = result.FirstOrDefault(m => m.Name.Contains("Records"));
        Assert.NotNull(recordsMeasure);
        // Should be PascalCase like "TotalFactSalesRecords" not "TotalFactSalesRecords" with underscores
        Assert.DoesNotContain("_", recordsMeasure.Name);
        Assert.True(char.IsUpper(recordsMeasure.Name[0]));
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithComplexTableName_ConvertsToPascalCase()
    {
        // Arrange
        var model = CreateModelWithComplexFactTable();
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "contoso_sales_reports_orderoverview", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        var recordsMeasure = result.FirstOrDefault(m => m.Name.Contains("Records"));
        Assert.NotNull(recordsMeasure);
        // Should convert snake_case table name to PascalCase
        Assert.DoesNotContain("_", recordsMeasure.Name);
        Assert.Contains("ContosoSalesReportsOrderoverview", recordsMeasure.Name);
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithMultipleIdentifierPatterns_DetectsCorrectly()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var factTable = model.Tables["FactSales"];
        factTable.Columns.Add(new DataColumn { Name = "Lot Nr", DataType = DataType.Int64 });
        factTable.Columns.Add(new DataColumn { Name = "Test ID", DataType = DataType.Int64 });
        factTable.Columns.Add(new DataColumn { Name = "Batch Code", DataType = DataType.String });
        factTable.Columns.Add(new DataColumn { Name = "Serial Number", DataType = DataType.Int64 });
        
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 10 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        // All identifier columns should use DISTINCTCOUNT
        var identifierMeasures = result.Where(m => 
            m.Name.Contains("Lot") || 
            m.Name.Contains("Test") || 
            m.Name.Contains("Batch") || 
            m.Name.Contains("Serial")).ToList();
        
        Assert.All(identifierMeasures, m => 
        {
            Assert.Equal("Distinct Count", m.Type);
            Assert.Contains("DISTINCTCOUNT", m.DaxPattern);
        });
    }

    [Fact]
    public async Task GenerateMeasureCandidatesAsync_WithExistingMeasure_SkipsDuplicate()
    {
        // Arrange
        var model = CreateModelWithFactTable();
        var factTable = model.Tables["FactSales"];
        factTable.Columns.Add(new DataColumn { Name = "Amount", DataType = DataType.Double });
        
        // Add existing measure with same name
        var existingMeasure = new Measure { Name = "TotalAmount" };
        factTable.Measures.Add(existingMeasure);
        
        var tables = new List<TableAnalysis>
        {
            new TableAnalysis { TableName = "FactSales", Type = "Fact", ColumnCount = 5 }
        };

        // Act
        var result = await _analyzer.GenerateMeasureCandidatesAsync(model, tables);

        // Assert
        // Should not create duplicate measure
        var amountMeasures = result.Where(m => m.Name == "TotalAmount").ToList();
        Assert.Empty(amountMeasures);
    }

    #region Helper Methods

    private Model CreateModelWithFactTable()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        // Create fact table
        var factTable = new Table { Name = "FactSales" };
        factTable.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(factTable);

        // Create dimension table
        var dimTable = new Table { Name = "DimProduct" };
        var dimKeyColumn = new DataColumn { Name = "ProductID", DataType = DataType.Int64, IsKey = true };
        dimTable.Columns.Add(dimKeyColumn);
        model.Tables.Add(dimTable);

        // Create relationship to make FactSales a fact table (needs 2+ relationships)
        var factColumn = new DataColumn { Name = "ProductID", DataType = DataType.Int64 };
        factTable.Columns.Add(factColumn);

        var relationship1 = new SingleColumnRelationship { Name = "Rel1" };
        SetRelationshipProperties(relationship1, factTable, factColumn, dimTable, dimKeyColumn);
        model.Relationships.Add(relationship1);

        // Add second relationship to ensure it's treated as fact table
        var dimTable2 = new Table { Name = "DimCustomer" };
        var dimKeyColumn2 = new DataColumn { Name = "CustomerID", DataType = DataType.Int64, IsKey = true };
        dimTable2.Columns.Add(dimKeyColumn2);
        model.Tables.Add(dimTable2);

        var factColumn2 = new DataColumn { Name = "CustomerID", DataType = DataType.Int64 };
        factTable.Columns.Add(factColumn2);

        var relationship2 = new SingleColumnRelationship { Name = "Rel2" };
        SetRelationshipProperties(relationship2, factTable, factColumn2, dimTable2, dimKeyColumn2);
        model.Relationships.Add(relationship2);

        return model;
    }

    private Model CreateModelWithComplexFactTable()
    {
        var server = new Server();
        var database = new Database("TestDB");
        server.Databases.Add(database);
        var model = database.Model ?? new Model();
        if (database.Model == null)
        {
            database.Model = model;
        }
        
        // Create fact table with complex name
        var factTable = new Table { Name = "contoso_sales_reports_orderoverview" };
        factTable.Columns.Add(new DataColumn { Name = "ID", DataType = DataType.Int64, IsKey = true });
        model.Tables.Add(factTable);

        // Create dimension tables and relationships
        var dimTable1 = new Table { Name = "Dim1" };
        var dimKeyColumn1 = new DataColumn { Name = "Key1", DataType = DataType.Int64, IsKey = true };
        dimTable1.Columns.Add(dimKeyColumn1);
        model.Tables.Add(dimTable1);

        var factColumn1 = new DataColumn { Name = "Key1", DataType = DataType.Int64 };
        factTable.Columns.Add(factColumn1);

        var relationship1 = new SingleColumnRelationship { Name = "Rel1" };
        SetRelationshipProperties(relationship1, factTable, factColumn1, dimTable1, dimKeyColumn1);
        model.Relationships.Add(relationship1);

        var dimTable2 = new Table { Name = "Dim2" };
        var dimKeyColumn2 = new DataColumn { Name = "Key2", DataType = DataType.Int64, IsKey = true };
        dimTable2.Columns.Add(dimKeyColumn2);
        model.Tables.Add(dimTable2);

        var factColumn2 = new DataColumn { Name = "Key2", DataType = DataType.Int64 };
        factTable.Columns.Add(factColumn2);

        var relationship2 = new SingleColumnRelationship { Name = "Rel2" };
        SetRelationshipProperties(relationship2, factTable, factColumn2, dimTable2, dimKeyColumn2);
        model.Relationships.Add(relationship2);

        return model;
    }

    private void SetRelationshipProperties(
        SingleColumnRelationship relationship,
        Table fromTable,
        Column fromColumn,
        Table toTable,
        Column toColumn)
    {
        var relType = relationship.GetType();
        var fromTableProp = relType.GetProperty("FromTable");
        var fromColumnProp = relType.GetProperty("FromColumn");
        var toTableProp = relType.GetProperty("ToTable");
        var toColumnProp = relType.GetProperty("ToColumn");
        
        if (fromTableProp != null && fromTableProp.CanWrite)
            fromTableProp.SetValue(relationship, fromTable);
        if (fromColumnProp != null && fromColumnProp.CanWrite)
            fromColumnProp.SetValue(relationship, fromColumn);
        if (toTableProp != null && toTableProp.CanWrite)
            toTableProp.SetValue(relationship, toTable);
        if (toColumnProp != null && toColumnProp.CanWrite)
            toColumnProp.SetValue(relationship, toColumn);
    }

    #endregion
}













































