using System;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

/// <summary>
/// Comprehensive unit tests for ModelIdentityService
/// Tests model identity tracking and verification
/// </summary>
public class ModelIdentityServiceTests
{
    #region Helper Methods

    private Model CreateTestModel(string modelName, string modelId)
    {
        // Create a proper model with database reference
        // TOM requires Database to be set on Model - we need to create both and link them
        var server = new Server();
        var database = new Database(modelName) { ID = modelId };
        var model = new Model();
        
        // Set the model on the database (this is how TOM works)
        database.Model = model;
        
        // Add to server to complete the relationship
        server.Databases.Add(database);
        
        // Verify the relationship is established
        if (model.Database == null || model.Database != database)
        {
            throw new InvalidOperationException($"Failed to create test model: Model.Database relationship not established. Database: {modelName}, ID: {modelId}");
        }
        
        return model;
    }

    #endregion

    #region CaptureModelIdentity Tests

    [Fact(Timeout = 5000)]
    public void CaptureModelIdentity_ShouldStoreModelInformation()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model = CreateTestModel("TestModel", "test-id-123");
        string workspacePath = @"C:\Workspace\Test.pbix";
        int port = 12345;

        // Act
        var identity = service.CaptureModelIdentity(model, workspacePath, port);

        // Assert
        Assert.NotNull(identity);
        Assert.Equal("TestModel", identity.ModelName);
        Assert.Equal("test-id-123", identity.ModelId);
        Assert.Equal(workspacePath, identity.WorkspacePath);
        Assert.Equal(port, identity.Port);
        Assert.NotNull(identity.SchemaHash);
        Assert.NotEmpty(identity.SchemaHash);
    }

    [Fact(Timeout = 5000)]
    public void CaptureModelIdentity_ShouldComputeSchemaHash()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model = CreateTestModel("TestModel", "test-id");

        // Add some tables to model
        var table1 = new Table { Name = "Table1" };
        table1.Columns.Add(new DataColumn { Name = "Col1" });
        model.Tables.Add(table1);

        var table2 = new Table { Name = "Table2" };
        table2.Columns.Add(new DataColumn { Name = "Col2" });
        model.Tables.Add(table2);

        // Act
        var identity1 = service.CaptureModelIdentity(model, null, null);
        var identity2 = service.CaptureModelIdentity(model, null, null);

        // Assert
        Assert.Equal(identity1.SchemaHash, identity2.SchemaHash); // Same model = same hash
    }

    [Fact(Timeout = 5000)]
    public void CaptureModelIdentity_WithDifferentModels_ShouldHaveDifferentHashes()
    {
        // Arrange
        var service = new ModelIdentityService();
        
        var model1 = CreateTestModel("Model1", "id1");
        var table1 = new Table { Name = "Table1" };
        model1.Tables.Add(table1);

        var model2 = CreateTestModel("Model2", "id2");
        var table2 = new Table { Name = "Table2" };
        model2.Tables.Add(table2);

        // Act
        var identity1 = service.CaptureModelIdentity(model1, null, null);
        var identity2 = service.CaptureModelIdentity(model2, null, null);

        // Assert
        Assert.NotEqual(identity1.SchemaHash, identity2.SchemaHash); // Different models = different hashes
    }

    #endregion

    #region VerifyModelIdentity Tests

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_FirstVerification_ShouldCaptureAndReturnValid()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model = CreateTestModel("TestModel", "test-id");

        // Act
        var result = service.VerifyModelIdentity(model, null, null);

        // Assert
        Assert.True(result.IsValid);
        Assert.True(result.IsFirstVerification);
        Assert.Null(result.MismatchReason);
    }

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_SameModel_ShouldReturnValid()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model = CreateTestModel("TestModel", "test-id-123");
        
        // Capture first
        service.CaptureModelIdentity(model, null, null);

        // Act - Verify same model
        var result = service.VerifyModelIdentity(model, null, null);

        // Assert
        Assert.True(result.IsValid);
        Assert.False(result.IsFirstVerification);
        Assert.Null(result.MismatchReason);
    }

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_DifferentModelId_ShouldReturnInvalid()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model1 = CreateTestModel("TestModel", "id-1");
        var model2 = CreateTestModel("TestModel", "id-2"); // Different ID
        
        // Capture first model
        service.CaptureModelIdentity(model1, null, null);

        // Act - Verify different model
        var result = service.VerifyModelIdentity(model2, null, null);

        // Assert
        Assert.False(result.IsValid);
        Assert.False(result.IsFirstVerification);
        Assert.NotNull(result.MismatchReason);
        Assert.Contains("Model ID mismatch", result.MismatchReason);
        Assert.NotNull(result.ExpectedIdentity);
        Assert.NotNull(result.CurrentIdentity);
    }

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_DifferentModelName_ShouldWarnButUpdate()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model1 = CreateTestModel("Model1", "same-id");
        var model2 = CreateTestModel("Model2", "same-id"); // Same ID, different name
        
        // Capture first model
        service.CaptureModelIdentity(model1, null, null);

        // Act - Verify model with same ID but different name
        var result = service.VerifyModelIdentity(model2, null, null);

        // Assert
        // Model ID matches, so it's valid (name change is less critical)
        Assert.True(result.IsValid);
        // Tracked identity should be updated with new name
        var tracked = service.GetTrackedIdentity();
        Assert.NotNull(tracked);
        Assert.Equal("Model2", tracked.ModelName); // Should be updated
    }

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_WithWorkspacePath_ShouldTrack()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model = CreateTestModel("TestModel", "test-id");
        string workspacePath = @"C:\Workspace\Test.pbix";

        // Act
        service.CaptureModelIdentity(model, workspacePath, null);
        var result = service.VerifyModelIdentity(model, workspacePath, null);

        // Assert
        Assert.True(result.IsValid);
        var tracked = service.GetTrackedIdentity();
        Assert.Equal(workspacePath, tracked?.WorkspacePath);
    }

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_WithPort_ShouldTrack()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model = CreateTestModel("TestModel", "test-id");
        int port = 12345;

        // Act
        service.CaptureModelIdentity(model, null, port);
        var result = service.VerifyModelIdentity(model, null, port);

        // Assert
        Assert.True(result.IsValid);
        var tracked = service.GetTrackedIdentity();
        Assert.Equal(port, tracked?.Port);
    }

    #endregion

    #region ClearTrackedIdentity Tests

    [Fact(Timeout = 5000)]
    public void ClearTrackedIdentity_ShouldRemoveTrackedIdentity()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model = CreateTestModel("TestModel", "test-id");
        service.CaptureModelIdentity(model, null, null);

        // Act
        service.ClearTrackedIdentity();

        // Assert
        var tracked = service.GetTrackedIdentity();
        Assert.Null(tracked);
    }

    [Fact(Timeout = 5000)]
    public void ClearTrackedIdentity_AfterClear_ShouldAllowNewCapture()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model1 = CreateTestModel("Model1", "id1");
        var model2 = CreateTestModel("Model2", "id2");
        
        service.CaptureModelIdentity(model1, null, null);
        service.ClearTrackedIdentity();

        // Act
        var identity = service.CaptureModelIdentity(model2, null, null);

        // Assert
        Assert.Equal("Model2", identity.ModelName);
        Assert.Equal("id2", identity.ModelId);
    }

    #endregion

    #region GetTrackedIdentity Tests

    [Fact(Timeout = 5000)]
    public void GetTrackedIdentity_WhenNotCaptured_ShouldReturnNull()
    {
        // Arrange
        var service = new ModelIdentityService();

        // Act
        var tracked = service.GetTrackedIdentity();

        // Assert
        Assert.Null(tracked);
    }

    [Fact(Timeout = 5000)]
    public void GetTrackedIdentity_AfterCapture_ShouldReturnIdentity()
    {
        // Arrange
        var service = new ModelIdentityService();
        var model = CreateTestModel("TestModel", "test-id");
        service.CaptureModelIdentity(model, null, null);

        // Act
        var tracked = service.GetTrackedIdentity();

        // Assert
        Assert.NotNull(tracked);
        Assert.Equal("TestModel", tracked.ModelName);
        Assert.Equal("test-id", tracked.ModelId);
    }

    #endregion

    #region Real-World Scenario Tests

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_ModelSwitchScenario_ShouldDetectMismatch()
    {
        // Arrange - Simulate user switching models
        var service = new ModelIdentityService();
        
        var originalModel = CreateTestModel("OriginalModel", "original-id");
        service.CaptureModelIdentity(originalModel, @"C:\Workspace\Original.pbix", 12345);

        var newModel = CreateTestModel("NewModel", "new-id"); // User opened different model

        // Act
        var result = service.VerifyModelIdentity(newModel, @"C:\Workspace\New.pbix", 12345);

        // Assert
        Assert.False(result.IsValid);
        Assert.Contains("original-id", result.MismatchReason ?? "");
        Assert.Contains("new-id", result.MismatchReason ?? "");
    }

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_ModelRenameScenario_ShouldHandleGracefully()
    {
        // Arrange - Simulate model rename (same ID, different name)
        var service = new ModelIdentityService();
        
        var model = CreateTestModel("OldName", "same-id");
        Assert.NotNull(model); // Ensure model is not null
        service.CaptureModelIdentity(model, null, null);

        // Model renamed in Power BI Desktop (same ID, new name)
        var renamedModel = CreateTestModel("NewName", "same-id");
        Assert.NotNull(renamedModel); // Ensure renamed model is not null

        // Act
        var result = service.VerifyModelIdentity(renamedModel, null, null);

        // Assert
        Assert.True(result.IsValid); // ID matches, so valid
        // Name should be updated in tracked identity
        var tracked = service.GetTrackedIdentity();
        Assert.Equal("NewName", tracked?.ModelName);
    }

    [Fact(Timeout = 5000)]
    public void VerifyModelIdentity_MultiplePowerBIDesktopInstances_ShouldDetectWrongInstance()
    {
        // Arrange - Two Power BI Desktop instances with different models
        var service = new ModelIdentityService();
        
        var model1 = CreateTestModel("Model1", "id1");
        service.CaptureModelIdentity(model1, @"C:\Workspace\Model1.pbix", 12345);

        // User accidentally connects to different instance
        var model2 = CreateTestModel("Model2", "id2");
        
        // Act
        var result = service.VerifyModelIdentity(model2, @"C:\Workspace\Model2.pbix", 54321);

        // Assert
        Assert.False(result.IsValid);
        Assert.NotNull(result.MismatchReason);
    }

    #endregion
}

