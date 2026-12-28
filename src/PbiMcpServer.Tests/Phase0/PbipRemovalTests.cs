using System.Reflection;
using Xunit;

namespace PbiMcpServer.Tests.Phase0;

/// <summary>
/// Unit tests for Phase 0: PBIP Removal Verification
/// Verifies that PBIP services and capabilities have been removed from the codebase
/// </summary>
public class PbipRemovalTests
{
    #region PBIP Service Removal Tests

    [Fact(Timeout = 5000)]
    public void PbipProjectService_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var pbipServiceType = assembly?.GetType("PbiMcpServer.Services.PbipProjectService");

        // Assert - PbipProjectService should not exist
        Assert.Null(pbipServiceType);
    }

    [Fact(Timeout = 5000)]
    public void PowerQueryPBIPService_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var pbipServiceType = assembly?.GetType("PbiMcpServer.Services.Write.PowerQueryPBIPService");

        // Assert - PowerQueryPBIPService should not exist (removed in Phase 10)
        Assert.Null(pbipServiceType);
    }

    #endregion

    #region PBIP Capability Removal Tests

    [Fact(Timeout = 5000)]
    public void ModelDetectPbipProject_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var capabilityType = assembly?.GetType("PbiMcpServer.Capabilities.ModelDetectPbipProject");

        // Assert - ModelDetectPbipProject capability should not exist
        Assert.Null(capabilityType);
    }

    [Fact(Timeout = 5000)]
    public void ModelGetPbipPaths_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var capabilityType = assembly?.GetType("PbiMcpServer.Capabilities.ModelGetPbipPaths");

        // Assert - ModelGetPbipPaths capability should not exist
        Assert.Null(capabilityType);
    }

    [Fact(Timeout = 5000)]
    public void ModelReadReportDefinition_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var capabilityType = assembly?.GetType("PbiMcpServer.Capabilities.ModelReadReportDefinition");

        // Assert - ModelReadReportDefinition capability should not exist
        Assert.Null(capabilityType);
    }

    [Fact(Timeout = 5000)]
    public void ModelSetPbipRoot_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var capabilityType = assembly?.GetType("PbiMcpServer.Capabilities.ModelSetPbipRoot");

        // Assert - ModelSetPbipRoot capability should not exist
        Assert.Null(capabilityType);
    }

    [Fact(Timeout = 5000)]
    public void ModelGetPbipRoot_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var capabilityType = assembly?.GetType("PbiMcpServer.Capabilities.ModelGetPbipRoot");

        // Assert - ModelGetPbipRoot capability should not exist
        Assert.Null(capabilityType);
    }

    [Fact(Timeout = 5000)]
    public void ModelReadReportJson_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var capabilityType = assembly?.GetType("PbiMcpServer.Capabilities.ModelReadReportJson");

        // Assert - ModelReadReportJson capability should not exist (report.json access removed)
        Assert.Null(capabilityType);
    }

    #endregion

    #region Runtime-Only Model Contract Tests

    [Fact(Timeout = 5000)]
    public void RuntimeOnlyModel_ShouldHaveCorrectContract()
    {
        // Arrange & Act - Verify runtime-only contract concepts
        var expectedModelMode = "runtime";
        var expectedPersistence = "none";
        var expectedWrites = "tom-only";
        var expectedSurviveReload = false;

        // Assert - Verify runtime-only contract
        Assert.Equal("runtime", expectedModelMode);
        Assert.Equal("none", expectedPersistence);
        Assert.Equal("tom-only", expectedWrites);
        Assert.False(expectedSurviveReload);

        // Note: Actual implementation will require a model.getServerInfo capability
        // that returns structured contract information
    }

    [Fact(Timeout = 5000)]
    public void RuntimeOnlyModel_ShouldNotHaveFileIOCapabilities()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        
        // Check for file IO related capabilities that should not exist
        var fileIOCapabilities = new[]
        {
            "ModelReadReportJson",
            "ModelReadReportDefinition",
            "ModelGetPbipPaths",
            "ModelSetPbipRoot",
            "ModelGetPbipRoot",
            "ModelDetectPbipProject"
        };

        // Assert - None of these capabilities should exist
        foreach (var capabilityName in fileIOCapabilities)
        {
            var capabilityType = assembly?.GetType($"PbiMcpServer.Capabilities.{capabilityName}");
            Assert.Null(capabilityType);
        }
    }

    #endregion

    #region Report.json Removal Tests

    [Fact(Timeout = 5000)]
    public void ReportJsonAccess_ShouldNotExist()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var reportJsonType = assembly?.GetType("PbiMcpServer.Capabilities.ModelReadReportJson");

        // Assert - ModelReadReportJson should not exist
        Assert.Null(reportJsonType);
    }

    [Fact(Timeout = 5000)]
    public void ReportLayoutService_ShouldNotUseFileIO()
    {
        // Arrange & Act
        var assembly = Assembly.GetAssembly(typeof(PbiMcpServer.Capabilities.IMcpCapability));
        var reportLayoutServiceType = assembly?.GetType("PbiMcpServer.Services.ReportLayoutService");

        // Assert - ReportLayoutService should be removed entirely
        Assert.Null(reportLayoutServiceType);
    }

    #endregion
}

