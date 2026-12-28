using Xunit;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Analysis;

namespace PbiMcpServer.Tests.Services.Analysis;

public class ModelGapAnalysisServiceTests
{
    private readonly ModelGapAnalysisService _service;
    
    public ModelGapAnalysisServiceTests()
    {
        _service = new ModelGapAnalysisService();
    }
    
    [Fact]
    public void AnalyzeDescriptions_WithDescriptions_ReturnsSuccess()
    {
        // Arrange
        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Table1",
                    Description = "Has description",
                    Columns = new List<ColumnMetadata>
                    {
                        new ColumnMetadata { Name = "Col1", Description = "Has description" }
                    },
                    Measures = new List<MeasureMetadata>()
                }
            },
            Relationships = new List<RelationshipMetadata>()
        };
        
        // Act
        var result = _service.AnalyzeDescriptions(metadata);
        
        // Assert
        Assert.True(result.Success);
        Assert.NotNull(result.Value);
        Assert.Equal(100.0, result.Value.TableCoveragePercentage);
    }
    
    [Fact]
    public void AnalyzeDescriptions_WithoutDescriptions_ReturnsGaps()
    {
        // Arrange
        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Table1",
                    Description = null,
                    Columns = new List<ColumnMetadata>
                    {
                        new ColumnMetadata { Name = "Col1", Description = null }
                    },
                    Measures = new List<MeasureMetadata>()
                }
            },
            Relationships = new List<RelationshipMetadata>()
        };
        
        // Act
        var result = _service.AnalyzeDescriptions(metadata);
        
        // Assert
        Assert.True(result.Success);
        Assert.NotNull(result.Value);
        Assert.Equal(0.0, result.Value.TableCoveragePercentage);
        Assert.Single(result.Value.TablesWithoutDescriptions);
    }
    
    [Fact]
    public void AnalyzeDescriptions_NullMetadata_ReturnsFailure()
    {
        // Act
        var result = _service.AnalyzeDescriptions(null!);
        
        // Assert
        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("null", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }
    
    [Fact]
    public void AnalyzeDescriptions_ExcludesDateTables()
    {
        // Arrange
        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "DateTable",
                    Description = null,
                    Columns = new List<ColumnMetadata>(),
                    Measures = new List<MeasureMetadata>()
                },
                new TableMetadata
                {
                    Name = "BusinessTable",
                    Description = null,
                    Columns = new List<ColumnMetadata>(),
                    Measures = new List<MeasureMetadata>()
                }
            },
            Relationships = new List<RelationshipMetadata>()
        };
        
        // Act
        var result = _service.AnalyzeDescriptions(metadata);
        
        // Assert
        Assert.True(result.Success);
        Assert.NotNull(result.Value);
        // Should only count BusinessTable, not DateTable
        Assert.Single(result.Value.TablesWithoutDescriptions);
        Assert.Equal("BusinessTable", result.Value.TablesWithoutDescriptions[0].TableName);
    }
    
    [Fact]
    public void AnalyzeMeasures_WithMeasures_ReturnsSuccess()
    {
        // Arrange
        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Table1",
                    Measures = new List<MeasureMetadata>
                    {
                        new MeasureMetadata { Name = "Measure1", Expression = "SUM(Table1[Col1])" }
                    }
                }
            },
            Relationships = new List<RelationshipMetadata>
            {
                new RelationshipMetadata { FromTable = "Table1", ToTable = "Table2" },
                new RelationshipMetadata { FromTable = "Table2", ToTable = "Table1" }
            }
        };
        
        // Act
        var result = _service.AnalyzeMeasures(metadata);
        
        // Assert
        Assert.True(result.Success);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.MeasuresWithoutDescriptions.Count > 0);
    }
    
    [Fact]
    public void AnalyzeMeasures_NoMeasures_ReturnsRecommendations()
    {
        // Arrange
        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "FactTable",
                    Measures = new List<MeasureMetadata>(),
                    Columns = new List<ColumnMetadata>
                    {
                        new ColumnMetadata { Name = "Amount", DataType = "Double" }
                    }
                }
            },
            Relationships = new List<RelationshipMetadata>
            {
                new RelationshipMetadata { FromTable = "FactTable", ToTable = "DimTable" },
                new RelationshipMetadata { FromTable = "DimTable", ToTable = "FactTable" }
            }
        };
        
        // Act
        var result = _service.AnalyzeMeasures(metadata);
        
        // Assert
        Assert.True(result.Success);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.RecommendedMeasures.Count > 0);
    }
    
    [Fact]
    public void AnalyzeMeasures_NullMetadata_ReturnsFailure()
    {
        // Act
        var result = _service.AnalyzeMeasures(null!);
        
        // Assert
        Assert.False(result.Success);
        Assert.NotNull(result.ErrorMessage);
        Assert.Contains("null", result.ErrorMessage, StringComparison.OrdinalIgnoreCase);
    }
}

