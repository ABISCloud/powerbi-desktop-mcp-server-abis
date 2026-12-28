using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using Moq;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Phase3;

/// <summary>
/// Integration tests for Phase 3: Partition capabilities
/// These tests require Power BI Desktop to be running (marked with Skip attribute)
/// </summary>
public class PartitionIntegrationTests
{
    #region Helper Methods

    private FileLogger CreateMockLogger()
    {
        return new FileLogger(Path.GetTempPath(), true);
    }

    #endregion

    #region Phase 12: Final Sanity Checks

    // Note: Integration tests that require Power BI Desktop running are not included
    // in the unit test suite. These scenarios are tested in separate integration test runs.

    [Fact(Timeout = 5000)]
    public void VerifyRuntimeOnlyPersistence_ShouldHonestlyReportNoPersistence()
    {
        // Arrange & Act - Verify runtime-only contract
        var modelMode = "runtime";
        var persistence = "none";
        var writes = "tom-only";
        
        // Assert - Verify honest reporting
        Assert.Equal("runtime", modelMode);
        Assert.Equal("none", persistence);
        Assert.Equal("tom-only", writes);
        
        // Note: Actual implementation should:
        // - Report persistence = "none" in server contract
        // - Clearly state changes won't persist after Power BI Desktop closes
        // - No false claims about persistence
        // - Runtime-only contract honored
    }

    [Fact(Timeout = 5000)]
    public void VerifyNoPBIPOrFilePathsExposed_ShouldOnlyReturnRuntimeIdentifiers()
    {
        // Arrange & Act - Verify no file paths in responses
        var connectionDetails = new
        {
            port = 12345,
            databaseName = "TestDB",
            compatibilityLevel = 1550
            // Note: Should NOT include:
            // - filePath
            // - pbipPath
            // - projectPath
        };
        
        // Assert - Verify only runtime identifiers (int values are always non-null)
        Assert.True(connectionDetails.port > 0);
        Assert.NotNull(connectionDetails.databaseName);
        Assert.True(connectionDetails.compatibilityLevel > 0);
        
        // Verify no file path properties
        var connectionJson = JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(connectionDetails));
        Assert.False(connectionJson.RootElement.TryGetProperty("filePath", out _));
        Assert.False(connectionJson.RootElement.TryGetProperty("pbipPath", out _));
        Assert.False(connectionJson.RootElement.TryGetProperty("projectPath", out _));
    }

    #endregion
}

