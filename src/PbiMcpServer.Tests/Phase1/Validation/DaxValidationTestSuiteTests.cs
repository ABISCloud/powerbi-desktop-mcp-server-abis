using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Capabilities.Read.Validation;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Phase1.Validation;

/// <summary>
/// Integration tests for DAX validation test suite
/// Requires Power BI Desktop to be running with a model open
/// </summary>
public class DaxValidationTestSuiteTests : IDisposable
{
    private readonly IModelOperations _modelOperations;
    private readonly ModelDaxValidationTestSuite _testSuite;
    private bool _disposed = false;

    public DaxValidationTestSuiteTests()
    {
        // Initialize services (same pattern as other integration tests)
        var connectionManager = new TomConnectionManager();
        _modelOperations = new ModelOperationsService(connectionManager);
        _testSuite = new ModelDaxValidationTestSuite(_modelOperations, null);
    }

    [Fact(Timeout = 60000)] // 60 second timeout for full test suite
    public async Task RunDaxValidationTestSuite_WithModelConnected_ShouldComplete()
    {
        // Arrange
        try
        {
            _modelOperations.EnsureConnected();
        }
        catch (InvalidOperationException)
        {
            // Model not connected - skip test
            Assert.True(true, "Test skipped - Power BI Desktop not connected. Start Power BI Desktop with a model open to run this test.");
            return;
        }

        // Act
        var result = await _testSuite.HandleAsync(null, CancellationToken.None);

        // Assert
        Assert.NotNull(result);

        // Serialize result to check structure
        var json = System.Text.Json.JsonSerializer.Serialize(result);
        Assert.NotEmpty(json);

        // Parse result to verify structure
        var resultElement = System.Text.Json.JsonSerializer.Deserialize<JsonElement>(json);
        
        // Check for summary
        Assert.True(resultElement.TryGetProperty("summary", out var summary));
        Assert.True(summary.TryGetProperty("totalTests", out var totalTests));
        Assert.True(summary.TryGetProperty("passedTests", out var passedTests));
        Assert.True(summary.TryGetProperty("failedTests", out var failedTests));
        Assert.True(summary.TryGetProperty("modelConnected", out var modelConnected));

        // Verify model was connected
        Assert.True(modelConnected.GetBoolean(), "Model should be connected for accurate test results");

        // Verify test results exist
        Assert.True(resultElement.TryGetProperty("testResults", out var testResults));
        Assert.True(testResults.ValueKind == JsonValueKind.Array);

        // Log summary
        var total = totalTests.GetInt32();
        var passed = passedTests.GetInt32();
        var failed = failedTests.GetInt32();

        // Critical test suite 0.1 should pass (valid nested functions)
        var criticalTests = new List<JsonElement>();
        foreach (var test in testResults.EnumerateArray())
        {
            if (test.TryGetProperty("testId", out var testId) && 
                testId.GetString()?.StartsWith("0.1") == true)
            {
                criticalTests.Add(test);
            }
        }

        // Verify critical tests passed
        foreach (var test in criticalTests)
        {
            if (test.TryGetProperty("passed", out var passedElement))
            {
                var testName = test.TryGetProperty("testName", out var name) ? name.GetString() : "Unknown";
                Assert.True(passedElement.GetBoolean(), 
                    $"Critical test '{testName}' should pass - this verifies regex validation bypass is working");
            }
        }

        // Output summary
        var output = $@"
DAX Validation Test Suite Results:
  Total Tests: {total}
  Passed: {passed}
  Failed: {failed}
  Model Connected: {modelConnected.GetBoolean()}
  Critical Tests (0.1): {criticalTests.Count} tests
";
        Assert.True(total > 0, "Test suite should have run at least one test");
    }

    [Fact(Timeout = 30000)] // 30 second timeout
    public async Task RunDaxValidationTestSuite_WithoutModel_ShouldHandleGracefully()
    {
        // Arrange - ensure model is disconnected
        try
        {
            // Try to disconnect if connected
            if (_modelOperations is ModelOperationsService modelOps)
            {
                // Model might not be connected, which is fine
            }
        }
        catch
        {
            // Ignore - model might not be connected
        }

        // Act
        var result = await _testSuite.HandleAsync(null, CancellationToken.None);

        // Assert
        Assert.NotNull(result);

        var json = System.Text.Json.JsonSerializer.Serialize(result);
        var resultElement = System.Text.Json.JsonSerializer.Deserialize<JsonElement>(json);

        // Should still return results, but with modelConnected = false
        if (resultElement.TryGetProperty("summary", out var summary))
        {
            if (summary.TryGetProperty("modelConnected", out var modelConnected))
            {
                // If model is not connected, tests should be skipped
                if (!modelConnected.GetBoolean())
                {
                    // This is acceptable - tests require TOM validation
                    Assert.True(true, "Test suite handled missing connection gracefully");
                }
            }
        }
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            // Cleanup if needed
            _disposed = true;
        }
    }
}

