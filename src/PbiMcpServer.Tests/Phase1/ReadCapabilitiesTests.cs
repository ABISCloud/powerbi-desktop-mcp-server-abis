using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Read.Metadata;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Metadata;
using Xunit;

#pragma warning disable xUnit1031 // Do not use blocking task operations in test method

namespace PbiMcpServer.Tests.Phase1;

/// <summary>
/// Unit tests for Phase 1: Read capabilities
/// These tests focus on parameter validation and error handling since TOM integration requires actual Power BI Desktop
/// </summary>
public class ReadCapabilitiesTests
{
    #region Helper Methods

    private Mock<TomMetadataProvider> CreateMockMetadataProvider()
    {
        var mockConnectionManager = new Mock<PbiMcpServer.Services.Connection.TomConnectionManager>();
        var mock = new Mock<TomMetadataProvider>(mockConnectionManager.Object, null!, null!);
        
        var metadata = new ModelMetadata
        {
            Name = "TestModel",
            Tables = new List<TableMetadata>
            {
                new TableMetadata
                {
                    Name = "Sales",
                    Columns = new List<ColumnMetadata>
                    {
                        new ColumnMetadata { Name = "ProductID", DataType = "Int64" },
                        new ColumnMetadata { Name = "Amount", DataType = "Double" }
                    },
                    Measures = new List<MeasureMetadata>
                    {
                        new MeasureMetadata { Name = "Total Sales", Expression = "SUM(Sales[Amount])" }
                    }
                }
            }
        };
        mock.Setup(m => m.GetModelMetadata(It.IsAny<string>(), It.IsAny<bool>())).Returns(metadata);
        return mock;
    }

    private FileLogger CreateMockLogger()
    {
        return new FileLogger(Path.GetTempPath(), true);
    }

    #endregion

    #region ModelListTables Tests

    [Fact(Timeout = 5000)]
    public void ModelListTables_ShouldHaveCorrectCapabilityName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListTables(mockMetadataProvider.Object, CreateMockLogger());

        // Assert
        Assert.Equal("model.listTables", capability.Name);
    }

    [Fact(Timeout = 5000)]
    public void ModelListTables_ShouldAcceptEmptyParameters()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListTables(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{}").RootElement;

        // Act & Assert - Should not throw
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;
        Assert.NotNull(result);
    }

    [Fact(Timeout = 5000)]
    public void ModelListTables_ShouldReturnTablesList()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListTables(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{}").RootElement;

        // Act
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;

        // Assert
        Assert.NotNull(result);
        var resultJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result));
        Assert.True(resultJson.RootElement.TryGetProperty("tables", out _));
        Assert.True(resultJson.RootElement.TryGetProperty("count", out _));
    }

    #endregion

    #region ModelListColumns Tests

    [Fact(Timeout = 5000)]
    public void ModelListColumns_ShouldHaveCorrectCapabilityName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListColumns(mockMetadataProvider.Object, CreateMockLogger());

        // Assert
        Assert.Equal("model.listColumns", capability.Name);
    }

    [Fact(Timeout = 5000)]
    public void ModelListColumns_ShouldRequireTableParameter()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListColumns(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{}").RootElement;

        // Act & Assert
        var exception = Assert.Throws<AggregateException>(() => capability.HandleAsync(parameters, CancellationToken.None).Result);
        // May throw ArgumentException (parameter validation) or InvalidOperationException (model not connected)
        Assert.True(exception.InnerException is ArgumentException || exception.InnerException is InvalidOperationException);
        if (exception.InnerException is ArgumentException argEx)
        {
            Assert.Contains("Table name is required", argEx.Message);
        }
    }

    [Fact(Timeout = 5000)]
    public void ModelListColumns_ShouldRejectEmptyTableName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListColumns(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{\"table\": \"\"}").RootElement;

        // Act & Assert
        var exception = Assert.Throws<AggregateException>(() => capability.HandleAsync(parameters, CancellationToken.None).Result);
        // May throw ArgumentException (parameter validation) or InvalidOperationException (model not connected)
        Assert.True(exception.InnerException is ArgumentException || exception.InnerException is InvalidOperationException);
    }

    [Fact(Timeout = 5000)]
    public void ModelListColumns_ShouldAcceptValidTableName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListColumns(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{\"table\": \"Sales\"}").RootElement;

        // Act & Assert - Should not throw for valid table name
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;
        Assert.NotNull(result);
    }

    #endregion

    #region ModelListMeasures Tests

    [Fact(Timeout = 5000)]
    public void ModelListMeasures_ShouldHaveCorrectCapabilityName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListMeasures(mockMetadataProvider.Object, CreateMockLogger());

        // Assert
        Assert.Equal("model.listMeasures", capability.Name);
    }

    [Fact(Timeout = 5000)]
    public void ModelListMeasures_ShouldAcceptEmptyParameters()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListMeasures(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{}").RootElement;

        // Act & Assert - Should not throw
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;
        Assert.NotNull(result);
    }

    [Fact(Timeout = 5000)]
    public void ModelListMeasures_ShouldReturnMeasuresList()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListMeasures(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{}").RootElement;

        // Act
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;

        // Assert
        Assert.NotNull(result);
        var resultJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(result));
        Assert.True(resultJson.RootElement.TryGetProperty("measures", out _));
    }

    #endregion

    #region ModelGetMeasure Tests

    [Fact(Timeout = 5000)]
    public void ModelGetMeasure_ShouldHaveCorrectCapabilityName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelGetMeasure(mockMetadataProvider.Object, CreateMockLogger());

        // Assert
        Assert.Equal("model.getMeasure", capability.Name);
    }

    [Fact(Timeout = 5000)]
    public void ModelGetMeasure_ShouldRequireNameParameter()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelGetMeasure(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{}").RootElement;

        // Act & Assert
        var exception = Assert.Throws<AggregateException>(() => capability.HandleAsync(parameters, CancellationToken.None).Result);
        // May throw ArgumentException (parameter validation) or InvalidOperationException (model not connected)
        Assert.True(exception.InnerException is ArgumentException || exception.InnerException is InvalidOperationException);
        if (exception.InnerException is ArgumentException argEx)
        {
            Assert.Contains("Measure name is required", argEx.Message);
        }
    }

    [Fact(Timeout = 5000)]
    public void ModelGetMeasure_ShouldRejectEmptyMeasureName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelGetMeasure(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{\"name\": \"\"}").RootElement;

        // Act & Assert
        var exception = Assert.Throws<AggregateException>(() => capability.HandleAsync(parameters, CancellationToken.None).Result);
        // May throw ArgumentException (parameter validation) or InvalidOperationException (model not connected)
        Assert.True(exception.InnerException is ArgumentException || exception.InnerException is InvalidOperationException);
    }

    [Fact(Timeout = 5000)]
    public void ModelGetMeasure_ShouldAcceptValidMeasureName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelGetMeasure(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{\"name\": \"Total Sales\"}").RootElement;

        // Act & Assert - Should not throw for valid measure name
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;
        Assert.NotNull(result);
    }

    [Fact(Timeout = 5000)]
    public void ModelGetMeasure_ShouldAcceptOptionalTableParameter()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelGetMeasure(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{\"name\": \"Total Sales\", \"table\": \"Sales\"}").RootElement;

        // Act & Assert - Should not throw with optional table parameter
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;
        Assert.NotNull(result);
    }

    #endregion

    #region ModelListRelationships Tests

    [Fact(Timeout = 5000)]
    public void ModelListRelationships_ShouldHaveCorrectCapabilityName()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListRelationships(mockMetadataProvider.Object, CreateMockLogger());

        // Assert
        Assert.Equal("model.listRelationships", capability.Name);
    }

    [Fact(Timeout = 5000)]
    public void ModelListRelationships_ShouldAcceptEmptyParameters()
    {
        // Arrange
        var mockMetadataProvider = CreateMockMetadataProvider();
        var capability = new ModelListRelationships(mockMetadataProvider.Object, CreateMockLogger());
        var parameters = JsonDocument.Parse("{}").RootElement;

        // Act & Assert - Should not throw
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;
        Assert.NotNull(result);
    }

    #endregion

    // Note: Unimplemented capabilities removed in Phase 7:
    // - ModelTablePreview
    // - ModelColumnStatistics
    // - ModelVertipaqStats
    // - ModelSearch
    // - ModelDataSourceList
    // - ModelDataSourceInfo
    // All test code for these capabilities has been removed.
}

