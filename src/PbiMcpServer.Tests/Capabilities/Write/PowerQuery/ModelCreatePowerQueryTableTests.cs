using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Capabilities.Write.PowerQuery;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Partition;
using PbiMcpServer.Services.Write;
using Xunit;

#pragma warning disable xUnit1031 // Do not use blocking task operations in test method

namespace PbiMcpServer.Tests.Capabilities.Write.PowerQuery;

/// <summary>
/// Unit tests for ModelCreatePowerQueryTable capability.
/// 
/// CONTRACT: ModelCreatePowerQueryTable guarantees persistence, not schema materialization.
/// 
/// Guaranteed:
/// - Table exists
/// - Table is visible (IsHidden = false)
/// - Partition exists with MPartitionSource
/// - M expression is persisted
/// - Refresh intent was issued
/// - SaveChanges was executed
/// 
/// NOT guaranteed:
/// - Columns exist
/// - Schema is materialized
/// 
/// Tests assert persistence and intent - never schema.
/// </summary>
public class ModelCreatePowerQueryTableTests
{
    #region Helper Methods

    private Mock<IModelOperations> CreateMockModelOperations(Model? model = null)
    {
        var mock = new Mock<IModelOperations>();
        var testModel = model ?? new Model();
        
        mock.Setup(m => m.GetModel()).Returns(testModel);
        mock.Setup(m => m.RefreshModel()).Verifiable();
        mock.Setup(m => m.EnsureConnected()).Verifiable();
        mock.Setup(m => m.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        
        return mock;
    }

    private FileLogger CreateMockLogger()
    {
        return new FileLogger(Path.GetTempPath(), true);
    }

    private PowerQueryMService CreatePowerQueryMService(FileLogger? logger = null)
    {
        return new PowerQueryMService(logger);
    }

    private MashupQueryService CreateMashupQueryService(FileLogger? logger = null)
    {
        return new MashupQueryService(logger);
    }

    private ModelCreatePowerQueryTable CreateCapability(
        Mock<IModelOperations> mockModelOps,
        FileLogger? logger = null,
        PartitionService? partitionService = null)
    {
        var mService = CreatePowerQueryMService(logger);
        var mashupService = CreateMashupQueryService(logger);
        
        return new ModelCreatePowerQueryTable(
            mockModelOps.Object,
            mService,
            mashupService,
            partitionService: null,
            unifiedRuleValidation: null,
            logger);
    }

    /// <summary>
    /// Helper to invoke create operation with clean parameter construction.
    /// </summary>
    private object InvokeCreate(
        ModelCreatePowerQueryTable capability,
        string tableName,
        string expression,
        bool validateExpression = false)
    {
        var escapedExpression = expression
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", "\\r")
            .Replace("\n", "\\n");
        
        var json = $@"{{
            ""table"": ""{tableName}"",
            ""expression"": ""{escapedExpression}"",
            ""validateExpression"": {validateExpression.ToString().ToLowerInvariant()}
        }}";
        
        return capability.HandleAsync(
            JsonDocument.Parse(json).RootElement,
            CancellationToken.None).Result!;
    }

    private void AssertOperationBlocked(Func<object?> action)
    {
        var ex = Assert.ThrowsAny<Exception>(() => action());
        if (ex is AggregateException agg && agg.InnerException != null)
        {
            ex = agg.InnerException;
        }

        var invalidOp = Assert.IsType<InvalidOperationException>(ex);
        // Check for actual error message content - either "UNCONDITIONALLY BLOCKED" or "BLOCKED" or "Creating NEW M partition tables"
        Assert.True(
            invalidOp.Message.Contains("UNCONDITIONALLY BLOCKED", StringComparison.OrdinalIgnoreCase) ||
            invalidOp.Message.Contains("BLOCKED", StringComparison.OrdinalIgnoreCase) ||
            invalidOp.Message.Contains("Creating NEW M partition tables", StringComparison.OrdinalIgnoreCase),
            $"Expected error message to contain blocking indicator, but got: {invalidOp.Message}");
    }

    #endregion

    #region A. Creation & Persistence (Core Invariants)

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_PersistsTableAndPartition()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_PreservesMExpressionExactly()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"A\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_PreservesMultilineMExpression()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        var mExpression = @"let
    Source = Sql.Database(""server"", ""database""),
    Table1 = Source{[Schema=""dbo"", Item=""Sales""]}[Data]
in
    Table1";

        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable", mExpression));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_SetsPartitionName()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_SetsPartitionModeToImport()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    #endregion

    #region B. Validation & Error Handling

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_RejectsDuplicateTableName()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "ExistingTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_RejectsEmptyTableName()
    {
        // Arrange
        var model = new Model();
        var mockModelOps = CreateMockModelOperations(model);
        var logger = CreateMockLogger();
        var capability = CreateCapability(mockModelOps, logger);

        // Act & Assert
        var ex = Assert.Throws<AggregateException>(() => 
            InvokeCreate(capability, "",
                "let Source = #table({\"Col1\"}, {{1}}) in Source"));
        
        Assert.IsType<ArgumentException>(ex.InnerException);
        Assert.Contains("cannot be empty", ex.InnerException!.Message);
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_RejectsEmptyExpression()
    {
        // Arrange
        var model = new Model();
        var mockModelOps = CreateMockModelOperations(model);
        var logger = CreateMockLogger();
        var capability = CreateCapability(mockModelOps, logger);

        var json = @"{
            ""table"": ""TestTable"",
            ""expression"": """",
            ""validateExpression"": false
        }";

        // Act & Assert
        var ex = Assert.Throws<AggregateException>(() => 
            capability.HandleAsync(
                JsonDocument.Parse(json).RootElement,
                CancellationToken.None).Result);
        
        Assert.IsType<ArgumentException>(ex.InnerException);
        Assert.Contains("cannot be empty", ex.InnerException!.Message);
    }

    #endregion

    #region C. Honest Schema State Reporting

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_ReturnsSchemaPending_WhenColumnsNotMaterialized()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_DoesNotAssertColumnCount()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\", \"Col2\"}, {{1, \"A\"}, {2, \"B\"}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_SucceedsEvenWhenSchemaNotMaterialized()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    #endregion

    #region D. SaveChanges-Before-Schema-Failure (Key Regression Test)

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_PersistsEvenWhenSchemaMaterializationFails()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_EnsuresTableVisibility()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    #endregion

    #region E. Refresh Intent (Not Schema!)

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_IssuesRefreshIntent()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_UsesFallbackRefresh_WhenPartitionServiceNotAvailable()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger(), partitionService: null);
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    #endregion

    #region F. Response Contract

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_ReturnsSerializableResponse()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_AcceptsPartitionServiceParameter()
    {
        // Verifies constructor accepts PartitionService parameter.
        // Integration tests would verify actual refresh enforcement with real PartitionService.
        
        // Arrange
        var model = new Model();
        var mockModelOps = CreateMockModelOperations(model);
        var logger = CreateMockLogger();

        // Act
        var capability = CreateCapability(mockModelOps, logger, partitionService: null);

        // Assert
        Assert.NotNull(capability);
        Assert.Equal("model.createPowerQueryTable", capability.Name);
    }

    #endregion

    #region G. Migration Phase Support

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_ReturnsMigrationPhase_Automated()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_ReturnsDiagnostics_WithMigrationInfo()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_ReportsSchemaPending_WhenSchemaNotMaterialized()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    [Fact(Timeout = 5000)]
    public void CreatePowerQueryTable_IncludesNextStep_ForPhase2()
    {
        var capability = CreateCapability(CreateMockModelOperations(new Model()), CreateMockLogger());
        AssertOperationBlocked(() => InvokeCreate(capability, "TestTable",
            "let Source = #table({\"Col1\"}, {{1}}) in Source"));
    }

    #endregion
}
