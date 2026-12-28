using Xunit;
using PbiMcpServer.Services.Analysis;

namespace PbiMcpServer.Tests.Services.Analysis;

public class PriorityCalculatorTests
{
    private readonly PriorityCalculator _calculator;
    
    public PriorityCalculatorTests()
    {
        _calculator = new PriorityCalculator();
    }
    
    [Fact]
    public void CalculateTablePriority_ReturnsScoreInRange()
    {
        // Arrange
        var context = new TableAnalysisContext
        {
            TableName = "TestTable",
            ColumnCount = 20,
            MeasureCount = 5,
            RelationshipCount = 3,
            IsReferencedInReports = false
        };
        
        // Act
        var result = _calculator.CalculateTablePriority(context);
        
        // Assert
        Assert.InRange(result.Score, 0, 100);
        Assert.NotEmpty(result.Rationale);
    }
    
    [Fact]
    public void CalculateTablePriority_FactTableHasHigherPriority()
    {
        // Arrange
        var factTable = new TableAnalysisContext
        {
            TableName = "FactTable",
            ColumnCount = 20,
            MeasureCount = 10,
            RelationshipCount = 5,
            IsReferencedInReports = true
        };
        
        var dimensionTable = new TableAnalysisContext
        {
            TableName = "DimensionTable",
            ColumnCount = 5,
            MeasureCount = 0,
            RelationshipCount = 1,
            IsReferencedInReports = false
        };
        
        // Act
        var factPriority = _calculator.CalculateTablePriority(factTable);
        var dimensionPriority = _calculator.CalculateTablePriority(dimensionTable);
        
        // Assert
        Assert.True(factPriority.Score > dimensionPriority.Score, 
            "Fact tables should have higher priority than dimension tables");
    }
    
    [Fact]
    public void CalculateColumnPriority_KeyColumnHasHigherPriority()
    {
        // Arrange
        var keyColumn = new ColumnAnalysisContext
        {
            TableName = "TestTable",
            ColumnName = "Id",
            DataType = "Int64",
            IsKey = true,
            RelationshipCount = 2,
            ReferencedInMeasureCount = 0
        };
        
        var regularColumn = new ColumnAnalysisContext
        {
            TableName = "TestTable",
            ColumnName = "Name",
            DataType = "String",
            IsKey = false,
            RelationshipCount = 0,
            ReferencedInMeasureCount = 0
        };
        
        // Act
        var keyPriority = _calculator.CalculateColumnPriority(keyColumn);
        var regularPriority = _calculator.CalculateColumnPriority(regularColumn);
        
        // Assert
        Assert.True(keyPriority.Score > regularPriority.Score,
            "Key columns should have higher priority than regular columns");
    }
    
    [Fact]
    public void CalculateMeasurePriority_ComplexExpressionHasHigherPriority()
    {
        // Arrange
        var complexMeasure = new MeasureAnalysisContext
        {
            MeasureName = "ComplexMeasure",
            TableName = "TestTable",
            Expression = "CALCULATE(SUM(Table[Column]), FILTER(Table, Table[Date] > EARLIER(Table[Date])))",
            DisplayFolder = null,
            ReferencedByMeasureCount = 3,
            UsedInReportCount = 5
        };
        
        var simpleMeasure = new MeasureAnalysisContext
        {
            MeasureName = "SimpleMeasure",
            TableName = "TestTable",
            Expression = "SUM(Table[Column])",
            DisplayFolder = "Measures",
            ReferencedByMeasureCount = 0,
            UsedInReportCount = 0
        };
        
        // Act
        var complexPriority = _calculator.CalculateMeasurePriority(complexMeasure);
        var simplePriority = _calculator.CalculateMeasurePriority(simpleMeasure);
        
        // Assert
        Assert.True(complexPriority.Score > simplePriority.Score,
            "Complex measures should have higher priority than simple measures");
    }
    
    [Fact]
    public void CalculateTablePriority_EdgeCase_ZeroColumns()
    {
        // Arrange
        var context = new TableAnalysisContext
        {
            TableName = "EmptyTable",
            ColumnCount = 0,
            MeasureCount = 0,
            RelationshipCount = 0,
            IsReferencedInReports = false
        };
        
        // Act
        var result = _calculator.CalculateTablePriority(context);
        
        // Assert
        Assert.InRange(result.Score, 0, 100);
    }
    
    [Fact]
    public void CalculateTablePriority_EdgeCase_ManyColumns()
    {
        // Arrange
        var context = new TableAnalysisContext
        {
            TableName = "WideTable",
            ColumnCount = 200,
            MeasureCount = 0,
            RelationshipCount = 0,
            IsReferencedInReports = false
        };
        
        // Act
        var result = _calculator.CalculateTablePriority(context);
        
        // Assert
        Assert.InRange(result.Score, 0, 100);
    }
}

