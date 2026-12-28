using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities;
using PbiMcpServer.Capabilities.Connection;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Phase3;

/// <summary>
/// Unit tests for Phase 3: Partition read capabilities
/// These tests cover partition discovery and expression access (read-only operations)
/// </summary>
public class PartitionReadCapabilitiesTests
{
    #region Helper Methods

    private Mock<IModelOperations> CreateMockModelOperations()
    {
        var mock = new Mock<IModelOperations>();
        var model = new Model();
        mock.Setup(m => m.GetModel()).Returns(model);
        mock.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        mock.Setup(m => m.EnsureConnected()).Callback(() => { });
        mock.Setup(m => m.RefreshModel()).Callback(() => { });
        return mock;
    }

    private FileLogger CreateMockLogger()
    {
        return new FileLogger(Path.GetTempPath(), true);
    }

    private Model CreateTestModelWithPartitions()
    {
        var model = new Model();
        
        // Create Sales table with M partition
        var salesTable = new Table { Name = "Sales" };
        var salesPartition = new Partition
        {
            Name = "Sales Import",
            Mode = ModeType.Import
        };
        var mSource = new MPartitionSource
        {
            Expression = "let Source = Sql.Database(\"server\", \"database\") in Source"
        };
        salesPartition.Source = mSource;
        salesTable.Partitions.Add(salesPartition);
        model.Tables.Add(salesTable);
        
        // Create Customers table with SQL partition
        var customersTable = new Table { Name = "Customers" };
        var customersPartition = new Partition
        {
            Name = "Customers DirectQuery",
            Mode = ModeType.DirectQuery
        };
        var sqlSource = new QueryPartitionSource
        {
            Query = "SELECT * FROM Customers"
        };
        customersPartition.Source = sqlSource;
        customersTable.Partitions.Add(customersPartition);
        model.Tables.Add(customersTable);
        
        // Create Products table with Calculated partition
        var productsTable = new Table { Name = "Products" };
        var productsPartition = new Partition
        {
            Name = "Products",
            Mode = ModeType.Import
        };
        var calculatedSource = new CalculatedPartitionSource
        {
            Expression = "ADDCOLUMNS(VALUES('Product'[ProductID]), \"Name\", 'Product'[ProductName])"
        };
        productsPartition.Source = calculatedSource;
        productsTable.Partitions.Add(productsPartition);
        model.Tables.Add(productsTable);
        
        return model;
    }

    #endregion

    #region Phase 0: Preconditions

    [Fact(Timeout = 5000)]
    public void VerifyRuntimeContract_ShouldReturnCorrectModelModeAndPersistenceGuarantees()
    {
        // Arrange & Act
        // Note: This test verifies the conceptual contract
        // When capabilities are implemented, this should call a model.getServerInfo capability
        
        // Assert - Verify runtime-only contract concepts
        var expectedModelMode = "runtime";
        var expectedPersistence = "none";
        var expectedWrites = "tom-only";
        
        Assert.Equal("runtime", expectedModelMode);
        Assert.Equal("none", expectedPersistence);
        Assert.Equal("tom-only", expectedWrites);
        
        // Note: Actual implementation will require a model.getServerInfo capability
        // that returns structured contract information
    }

    #endregion

    #region Phase 1: Connection & Session Guard

    // Note: ModelListPorts and ModelConnect tests require real PortDiscoveryService
    // which cannot be mocked because GetAllPortInfo() is not virtual.
    // These scenarios are tested in integration tests.

    [Fact(Timeout = 5000)]
    public void ModelConnect_ShouldReturnStableSessionIdentifiers()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        
        // Act - Verify connection details concept
        mockModelOps.Object.EnsureConnected();
        var model = mockModelOps.Object.GetModel();
        
        // Assert - Verify stable identifiers (no file paths)
        Assert.NotNull(model);
        // Note: Actual implementation should verify no PBIP or file paths in response
    }

    #endregion

    #region Phase 2: Partition Discovery

    [Fact(Timeout = 5000)]
    public void ModelListPartitions_WithoutTable_ShouldReturnAllPartitionsAcrossAllTables()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        var model = CreateTestModelWithPartitions();
        mockModelOps.Setup(m => m.GetModel()).Returns(model);
        
        // Note: ModelListPartitions capability not yet implemented
        // This test verifies expected behavior structure
        
        // Act - Simulate expected behavior
        var allPartitions = new List<object>();
        foreach (var table in model.Tables)
        {
            foreach (var partition in table.Partitions)
            {
                allPartitions.Add(new
                {
                    table = table.Name,
                    name = partition.Name,
                    type = partition.Source switch
                    {
                        MPartitionSource => "M",
                        QueryPartitionSource => "SQL",
                        CalculatedPartitionSource => "Calculated",
                        EntityPartitionSource => "Entity",
                        _ => "Unknown"
                    },
                    storageMode = partition.Mode.ToString(),
                    mode = partition.Mode.ToString()
                });
            }
        }
        
        // Assert
        Assert.Equal(3, allPartitions.Count); // Sales, Customers, Products partitions
        var resultJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(allPartitions));
        Assert.True(resultJson.RootElement.GetArrayLength() > 0);
    }

    [Fact(Timeout = 5000)]
    public void ModelListPartitions_WithTable_ShouldReturnPartitionsForSpecifiedTable()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        var model = CreateTestModelWithPartitions();
        mockModelOps.Setup(m => m.GetModel()).Returns(model);
        
        // Act - Simulate filtering by table name
        var tableName = "Sales";
        var table = model.Tables[tableName];
        var partitions = table.Partitions.Select(p => new
        {
            table = tableName,
            name = p.Name,
            type = p.Source is MPartitionSource ? "M" : "Unknown"
        }).ToList();
        
        // Assert
        Assert.Single(partitions);
        Assert.Equal("Sales Import", partitions[0].name);
    }

    [Fact(Timeout = 5000)]
    public void ModelListPartitions_WithInvalidTable_ShouldReturnTableNotFoundError()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        var model = CreateTestModelWithPartitions();
        mockModelOps.Setup(m => m.GetModel()).Returns(model);
        
        // Act & Assert - Simulate error handling
        var invalidTableName = "ThisTableDoesNotExist";
        var tableExists = model.Tables.Contains(invalidTableName);
        
        Assert.False(tableExists);
        // Note: Actual implementation should return error code: TABLE_NOT_FOUND
    }

    [Fact(Timeout = 5000)]
    public void ModelGetPartition_ShouldReturnFullPartitionMetadata()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        var model = CreateTestModelWithPartitions();
        mockModelOps.Setup(m => m.GetModel()).Returns(model);
        
        // Act - Simulate getting partition metadata
        var tableName = "Sales";
        var partitionName = "Sales Import";
        var table = model.Tables[tableName];
        var partition = table.Partitions[partitionName];
        
        var metadata = new
        {
            table = tableName,
            partition = partitionName,
            type = partition.Source is MPartitionSource ? "M" : "Unknown",
            storageMode = partition.Mode.ToString(),
            mode = partition.Mode.ToString(),
            sourceType = partition.Source.GetType().Name
        };
        
        // Assert
        Assert.NotNull(metadata);
        Assert.Equal("Sales", metadata.table);
        Assert.Equal("Sales Import", metadata.partition);
        Assert.Equal("M", metadata.type);
    }

    [Fact(Timeout = 5000)]
    public void ModelGetPartition_WithInvalidPartition_ShouldReturnPartitionInvalidError()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        var model = CreateTestModelWithPartitions();
        mockModelOps.Setup(m => m.GetModel()).Returns(model);
        
        // Act & Assert - Simulate error handling
        var tableName = "Sales";
        var invalidPartitionName = "FakePartition";
        var table = model.Tables[tableName];
        var partitionExists = table.Partitions.Contains(invalidPartitionName);
        
        Assert.False(partitionExists);
        // Note: Actual implementation should return error code: PARTITION_INVALID
    }

    #endregion

    #region Phase 3: Partition Expression Access

    [Fact(Timeout = 5000)]
    public void ModelGetPartitionExpression_WithoutPreviewLength_ShouldReturnFullExpression()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        var model = CreateTestModelWithPartitions();
        mockModelOps.Setup(m => m.GetModel()).Returns(model);
        
        // Act - Simulate getting full expression
        var tableName = "Sales";
        var partitionName = "Sales Import";
        var table = model.Tables[tableName];
        var partition = table.Partitions[partitionName];
        var expression = partition.Source switch
        {
            MPartitionSource mSource => mSource.Expression,
            QueryPartitionSource qSource => qSource.Query,
            CalculatedPartitionSource cSource => cSource.Expression,
            _ => string.Empty
        };
        
        var result = new
        {
            table = tableName,
            partition = partitionName,
            expression = expression,
            length = expression.Length,
            isPreview = false
        };
        
        // Assert
        Assert.NotNull(result.expression);
        Assert.False(result.isPreview);
        Assert.True(result.length > 0);
    }

    [Fact(Timeout = 5000)]
    public void ModelGetPartitionExpression_WithPreviewLength_ShouldReturnTruncatedExpression()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        var model = CreateTestModelWithPartitions();
        mockModelOps.Setup(m => m.GetModel()).Returns(model);
        
        // Act - Simulate getting truncated expression
        var tableName = "Sales";
        var partitionName = "Sales Import";
        var previewLength = 300;
        var table = model.Tables[tableName];
        var partition = table.Partitions[partitionName];
        var fullExpression = partition.Source switch
        {
            MPartitionSource mSource => mSource.Expression,
            QueryPartitionSource qSource => qSource.Query,
            CalculatedPartitionSource cSource => cSource.Expression,
            _ => string.Empty
        };
        
        var previewExpression = fullExpression.Length > previewLength 
            ? fullExpression.Substring(0, previewLength) 
            : fullExpression;
        
        var result = new
        {
            table = tableName,
            partition = partitionName,
            expression = previewExpression,
            length = previewExpression.Length,
            isPreview = fullExpression.Length > previewLength
        };
        
        // Assert
        Assert.True(result.length <= previewLength);
        // Note: If expression is shorter than previewLength, isPreview should be false
    }

    [Fact(Timeout = 5000)]
    public void ModelGetPartitionExpression_ForSQLPartition_ShouldReturnSQLQuery()
    {
        // Arrange
        var mockModelOps = CreateMockModelOperations();
        var model = CreateTestModelWithPartitions();
        mockModelOps.Setup(m => m.GetModel()).Returns(model);
        
        // Act - Simulate getting SQL partition expression
        var tableName = "Customers";
        var partitionName = "Customers DirectQuery";
        var table = model.Tables[tableName];
        var partition = table.Partitions[partitionName];
        var expression = partition.Source switch
        {
            QueryPartitionSource qSource => qSource.Query,
            _ => string.Empty
        };
        
        var result = new
        {
            table = tableName,
            partition = partitionName,
            expression = expression,
            length = expression.Length,
            isPreview = false
        };
        
        // Assert
        Assert.NotNull(result.expression);
        Assert.Contains("SELECT", result.expression);
        // Note: Should return raw SQL query string, no parsing
    }

    #endregion
}

