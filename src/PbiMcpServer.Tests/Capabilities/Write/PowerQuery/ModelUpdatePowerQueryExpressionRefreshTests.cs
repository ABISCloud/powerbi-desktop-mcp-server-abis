using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.PowerQuery;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Write;
using Xunit;

#pragma warning disable xUnit1031 // Do not use blocking task operations in test method

namespace PbiMcpServer.Tests.Capabilities.Write.PowerQuery;

/// <summary>
/// Unit tests for ModelUpdatePowerQueryExpression refresh enforcement.
/// Tests verify that partition refresh is enforced and columns are verified after update.
/// Note: These tests focus on the refresh enforcement logic structure since PartitionService
/// is a concrete class that requires integration testing.
/// </summary>
public class ModelUpdatePowerQueryExpressionRefreshTests
{
    #region Helper Methods

    private Mock<IModelOperations> CreateMockModelOperations(Model? model = null)
    {
        var mock = new Mock<IModelOperations>();
        var testModel = model ?? new Model();
        
        mock.Setup(m => m.GetModel()).Returns(testModel);
        mock.Setup(m => m.RefreshModel()).Verifiable();
        mock.Setup(m => m.EnsureConnected()).Verifiable();
        
        return mock;
    }

    private TomMetadataProvider CreateMockMetadataProvider(Model model, string tableName, string mExpression)
    {
        // Create a test subclass that overrides GetModelMetadata to return test data
        // Since TomMetadataProvider is a concrete class, we can't mock it directly
        var mockConnectionManager = new Mock<TomConnectionManager>(MockBehavior.Loose);
        var logger = CreateMockLogger();
        
        // Create a test subclass that returns our test metadata
        var testProvider = new TestTomMetadataProvider(mockConnectionManager.Object, null, logger, model, tableName, mExpression);
        
        return testProvider;
    }
    
    // Test subclass to provide test metadata without requiring real TOM connection
    private class TestTomMetadataProvider : TomMetadataProvider
    {
        private readonly ModelMetadata _testMetadata;
        
        public TestTomMetadataProvider(
            TomConnectionManager connectionManager,
            PortDiscoveryService? portDiscovery,
            FileLogger? logger,
            Model model,
            string tableName,
            string mExpression)
            : base(connectionManager, portDiscovery, logger)
        {
            // Create test metadata
            var tableMetadata = new TableMetadata
            {
                Name = tableName,
                Partitions = new List<PartitionMetadata>
                {
                    new PartitionMetadata
                    {
                        Name = "Partition",
                        MExpression = mExpression,
                        SourceType = "MPartitionSource"
                    }
                }
            };
            
            _testMetadata = new ModelMetadata
            {
                Tables = new List<TableMetadata> { tableMetadata }
            };
        }
        
        public override ModelMetadata GetModelMetadata(string? databaseName = null, bool forceRefresh = false)
        {
            return _testMetadata;
        }
    }

    private PowerQueryMService CreatePowerQueryMService()
    {
        // Use real service since methods are not virtual and can't be mocked
        var logger = CreateMockLogger();
        return new PowerQueryMService(logger);
    }

    private MashupQueryService CreateMashupQueryService()
    {
        // Use real service since methods are not virtual and can't be mocked
        var logger = CreateMockLogger();
        return new MashupQueryService(logger);
    }

    private FileLogger CreateMockLogger()
    {
        return new FileLogger(Path.GetTempPath(), true);
    }

    #endregion

    #region Refresh Enforcement Tests

    [Fact(Timeout = 5000)]
    public void UpdatePowerQueryExpression_ShouldUseFallbackRefresh_WhenPartitionServiceNotAvailable()
    {
        // Arrange
        var model = new Model();
        var tableName = "TestTable";
        var existingTable = new Microsoft.AnalysisServices.Tabular.Table { Name = tableName };
        var partition = new Microsoft.AnalysisServices.Tabular.Partition 
        { 
            Name = "Partition",
            Source = new MPartitionSource { Expression = "let Source = #table({\"Col1\"}, {{1}}) in Source" }
        };
        existingTable.Partitions.Add(partition);
        model.Tables.Add(existingTable);
        
        var mockModelOps = CreateMockModelOperations(model);
        var metadataProvider = CreateMockMetadataProvider(model, tableName, partition.Source.ToString() ?? "");
        var mService = CreatePowerQueryMService();
        var mashupService = CreateMashupQueryService();
        var logger = CreateMockLogger();
        
        // No PartitionService provided (null) - tests fallback path
        var capability = new ModelUpdatePowerQueryExpression(
            mockModelOps.Object,
            metadataProvider,
            mService,
            mashupService,
            logger,
            partitionService: null);
        
        var newExpression = "let Source = #table({\"Col1\", \"Col2\"}, {{1, \"A\"}}) in Source";
        var parameters = JsonDocument.Parse($@"{{
            ""table"": ""{tableName}"",
            ""expression"": ""{newExpression.Replace("\"", "\\\"")}"",
            ""validateExpression"": false
        }}").RootElement;
        
        // Act
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;
        
        // Assert
        Assert.NotNull(result);
        
        // Verify model refresh was called (for fallback path)
        mockModelOps.Verify(m => m.RefreshModel(), Times.AtLeastOnce);
        
        // Verify partition exists and can be accessed
        Assert.True(model.Tables.Contains(tableName));
        var table = model.Tables[tableName];
        Assert.True(table.Partitions.Count > 0);
    }

    [Fact(Timeout = 5000)]
    public void UpdatePowerQueryExpression_ShouldVerifyTableExists_AfterRefresh()
    {
        // Arrange
        var model = new Model();
        var tableName = "TestTable";
        var existingTable = new Microsoft.AnalysisServices.Tabular.Table { Name = tableName };
        var partition = new Microsoft.AnalysisServices.Tabular.Partition 
        { 
            Name = "Partition",
            Source = new MPartitionSource { Expression = "let Source = #table({\"Col1\"}, {{1}}) in Source" }
        };
        existingTable.Partitions.Add(partition);
        model.Tables.Add(existingTable);
        
        var mockModelOps = CreateMockModelOperations(model);
        var metadataProvider = CreateMockMetadataProvider(model, tableName, partition.Source.ToString() ?? "");
        var mService = CreatePowerQueryMService();
        var mashupService = CreateMashupQueryService();
        var logger = CreateMockLogger();
        
        // No PartitionService - tests fallback path
        var capability = new ModelUpdatePowerQueryExpression(
            mockModelOps.Object,
            metadataProvider,
            mService,
            mashupService,
            logger,
            partitionService: null);
        
        var newExpression = "let Source = #table({\"Col1\", \"Col2\"}, {{1, \"A\"}}) in Source";
        var parameters = JsonDocument.Parse($@"{{
            ""table"": ""{tableName}"",
            ""expression"": ""{newExpression.Replace("\"", "\\\"")}"",
            ""validateExpression"": false
        }}").RootElement;
        
        // Act
        var result = capability.HandleAsync(parameters, CancellationToken.None).Result;
        
        // Assert
        Assert.NotNull(result);
        
        // Verify model refresh was called after partition refresh
        // (This ensures table state is synced, including columns)
        mockModelOps.Verify(m => m.RefreshModel(), Times.AtLeastOnce);
        
        // Verify EnsureConnected was called to get refreshed model
        mockModelOps.Verify(m => m.EnsureConnected(), Times.AtLeastOnce);
        
        // Verify table exists in model after refresh
        Assert.True(model.Tables.Contains(tableName));
    }

    [Fact(Timeout = 5000)]
    public void UpdatePowerQueryExpression_ShouldAcceptPartitionServiceParameter()
    {
        // This test verifies that the constructor accepts PartitionService parameter
        // (Integration tests would verify actual refresh enforcement)
        
        // Arrange
        var model = new Model();
        var tableName = "TestTable";
        var existingTable = new Microsoft.AnalysisServices.Tabular.Table { Name = tableName };
        var partition = new Microsoft.AnalysisServices.Tabular.Partition 
        { 
            Name = "Partition",
            Source = new MPartitionSource { Expression = "let Source = #table({\"Col1\"}, {{1}}) in Source" }
        };
        existingTable.Partitions.Add(partition);
        model.Tables.Add(existingTable);
        
        var mockModelOps = CreateMockModelOperations(model);
        var metadataProvider = CreateMockMetadataProvider(model, tableName, partition.Source.ToString() ?? "");
        var mService = CreatePowerQueryMService();
        var mashupService = CreateMashupQueryService();
        var logger = CreateMockLogger();
        
        // Act - Constructor should accept null PartitionService
        var capability = new ModelUpdatePowerQueryExpression(
            mockModelOps.Object,
            metadataProvider,
            mService,
            mashupService,
            logger,
            partitionService: null);
        
        // Assert - Constructor succeeded
        Assert.NotNull(capability);
        Assert.Equal("model.updatePowerQueryExpression", capability.Name);
    }

    #endregion
}

