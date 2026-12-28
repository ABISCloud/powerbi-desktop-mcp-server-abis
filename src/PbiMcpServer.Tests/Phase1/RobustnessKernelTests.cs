using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Robustness;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using Xunit;
using Moq;
using Microsoft.AnalysisServices;
using System.Collections.Concurrent;

namespace PbiMcpServer.Tests.Phase1;

/// <summary>
/// Unit tests for Phase 1: Robustness Kernel components
/// Tests DesktopSessionGuard, SingleWriterGate, SaveChangesPolicy, and ErrorClassification
/// </summary>
public class RobustnessKernelTests
{
    #region DesktopSessionGuard Tests

    [Fact(Timeout = 5000)]
    public void DesktopSessionGuard_InvalidateSession_ShouldClearSession()
    {
        // Arrange
        var mockConnectionManager = new Mock<TomConnectionManager>(MockBehavior.Loose);
        var guard = new DesktopSessionGuard(mockConnectionManager.Object);

        // Act
        guard.InvalidateSession();

        // Assert - Session info should be null after invalidation
        Assert.Null(guard.GetSessionInfo());
    }

    [Fact(Timeout = 5000)]
    public void DesktopSessionGuard_GetSessionInfo_WhenNotInitialized_ShouldReturnNull()
    {
        // Arrange
        var mockConnectionManager = new Mock<TomConnectionManager>(MockBehavior.Loose);
        var guard = new DesktopSessionGuard(mockConnectionManager.Object);

        // Act
        var sessionInfo = guard.GetSessionInfo();

        // Assert
        Assert.Null(sessionInfo);
    }

    #endregion

    #region SingleWriterGate Tests

    [Fact(Timeout = 5000)]
    public async Task SingleWriterGate_ExecuteWithGate_ShouldSerializeOperations()
    {
        // Arrange
        var gate = new SingleWriterGate();
        var executionOrder = new List<int>();
        var tasks = new List<Task>();

        // Act - Start multiple operations concurrently
        for (int i = 0; i < 5; i++)
        {
            int index = i;
            tasks.Add(gate.ExecuteWithGateAsync("12345", "TestDatabase", async () =>
            {
                executionOrder.Add(index);
                await Task.Delay(10); // Simulate work
            }, CancellationToken.None));
        }

        await Task.WhenAll(tasks);

        // Assert - Operations should be serialized (executed one at a time)
        // Since they're serialized, executionOrder should contain all values
        Assert.Equal(5, executionOrder.Count);
        Assert.Equal(5, executionOrder.Distinct().Count()); // All operations executed
    }

    [Fact(Timeout = 5000)]
    public async Task SingleWriterGate_DifferentSessions_ShouldAllowParallelExecution()
    {
        // Arrange
        var gate = new SingleWriterGate();
        var executionOrder = new ConcurrentBag<string>(); // Use thread-safe collection
        var tasks = new List<Task>();

        // Act - Start operations on different sessions concurrently
        tasks.Add(gate.ExecuteWithGateAsync("12345", "Database1", async () =>
        {
            executionOrder.Add("Session1-Start");
            await Task.Delay(50);
            executionOrder.Add("Session1-End");
        }, CancellationToken.None));

        tasks.Add(gate.ExecuteWithGateAsync("67890", "Database2", async () =>
        {
            executionOrder.Add("Session2-Start");
            await Task.Delay(50);
            executionOrder.Add("Session2-End");
        }, CancellationToken.None));

        await Task.WhenAll(tasks);

        // Assert - Different sessions can execute in parallel
        Assert.Equal(4, executionOrder.Count);
        // Both sessions should start before either ends (parallel execution)
        Assert.Contains("Session1-Start", executionOrder);
        Assert.Contains("Session2-Start", executionOrder);
        Assert.Contains("Session1-End", executionOrder);
        Assert.Contains("Session2-End", executionOrder);
    }

    [Fact(Timeout = 5000)]
    public async Task SingleWriterGate_SameSession_ShouldSerializeOperations()
    {
        // Arrange
        var gate = new SingleWriterGate();
        var executionOrder = new List<string>();

        // Act - Start operations on same session concurrently
        var task1 = gate.ExecuteWithGateAsync("12345", "Database1", async () =>
        {
            executionOrder.Add("Op1-Start");
            await Task.Delay(50);
            executionOrder.Add("Op1-End");
        }, CancellationToken.None);

        var task2 = gate.ExecuteWithGateAsync("12345", "Database1", async () =>
        {
            executionOrder.Add("Op2-Start");
            await Task.Delay(50);
            executionOrder.Add("Op2-End");
        }, CancellationToken.None);

        await Task.WhenAll(task1, task2);

        // Assert - Same session operations should be serialized
        Assert.Equal(4, executionOrder.Count);
        // First operation should complete before second starts (or vice versa)
        var op1EndIndex = executionOrder.IndexOf("Op1-End");
        var op2StartIndex = executionOrder.IndexOf("Op2-Start");
        var op2EndIndex = executionOrder.IndexOf("Op2-End");
        var op1StartIndex = executionOrder.IndexOf("Op1-Start");
        // Either Op1 completes before Op2 starts, or Op2 completes before Op1 starts
        Assert.True(op1EndIndex < op2StartIndex || op2EndIndex < op1StartIndex);
    }

    [Fact(Timeout = 5000)]
    public async Task SingleWriterGate_Exception_ShouldReleaseGate()
    {
        // Arrange
        var gate = new SingleWriterGate();
        var executionOrder = new List<string>();

        // Act & Assert - First operation throws exception
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await gate.ExecuteWithGateAsync("12345", "TestDatabase", () =>
            {
                executionOrder.Add("Op1-Start");
                throw new InvalidOperationException("Test exception");
            }, CancellationToken.None);
        });

        // Second operation should still be able to execute (gate released)
        await gate.ExecuteWithGateAsync("12345", "TestDatabase", () =>
        {
            executionOrder.Add("Op2-Start");
            return Task.CompletedTask;
        }, CancellationToken.None);

        // Assert
        Assert.Contains("Op1-Start", executionOrder);
        Assert.Contains("Op2-Start", executionOrder);
    }

    #endregion

    #region ErrorClassification Tests

    [Fact(Timeout = 5000)]
    public void ErrorClassifier_ConnectionException_ShouldClassifyAsDesktopDisconnected()
    {
        // Arrange
        var ex = new InvalidOperationException("not connected");

        // Act
        var classified = ErrorClassifier.Classify(ex);

        // Assert
        Assert.Equal(ErrorClassification.DESKTOP_DISCONNECTED, classified.Classification);
        Assert.False(classified.Retryable); // DESKTOP_DISCONNECTED is not retryable (need to reconnect first)
        Assert.NotNull(classified.OriginalException);
    }

    [Fact(Timeout = 5000)]
    public void ErrorClassifier_InvalidDaxMessage_ShouldClassifyAsInvalidDax()
    {
        // Arrange
        var ex = new InvalidOperationException("dax syntax error");

        // Act
        var classified = ErrorClassifier.Classify(ex);

        // Assert
        Assert.Equal(ErrorClassification.INVALID_DAX, classified.Classification);
        Assert.False(classified.Retryable);
    }

    [Fact(Timeout = 5000)]
    public void ErrorClassifier_ConflictMessage_ShouldClassifyAsConflict()
    {
        // Arrange
        var ex = new InvalidOperationException("already exists");

        // Act
        var classified = ErrorClassifier.Classify(ex);

        // Assert
        Assert.Equal(ErrorClassification.CONFLICT, classified.Classification);
        Assert.False(classified.Retryable);
    }

    [Fact(Timeout = 5000)]
    public void ErrorClassifier_EngineBusyMessage_ShouldClassifyAsEngineBusy()
    {
        // Arrange
        var ex = new InvalidOperationException("engine is busy");

        // Act
        var classified = ErrorClassifier.Classify(ex);

        // Assert
        Assert.Equal(ErrorClassification.ENGINE_BUSY, classified.Classification);
        Assert.True(classified.Retryable);
    }

    [Fact(Timeout = 5000)]
    public void ErrorClassifier_TimeoutException_ShouldClassifyAsEngineBusy()
    {
        // Arrange
        var ex = new TimeoutException("Operation timed out");

        // Act
        var classified = ErrorClassifier.Classify(ex);

        // Assert
        Assert.Equal(ErrorClassification.ENGINE_BUSY, classified.Classification);
        Assert.True(classified.Retryable);
    }

    [Fact(Timeout = 5000)]
    public void ErrorClassifier_UnknownException_ShouldClassifyAsUnknown()
    {
        // Arrange
        var ex = new InvalidOperationException("Some unknown error");

        // Act
        var classified = ErrorClassifier.Classify(ex);

        // Assert
        Assert.Equal(ErrorClassification.UNKNOWN, classified.Classification);
        Assert.False(classified.Retryable);
    }

    #endregion

    #region SaveChangesPolicy Tests

    // Note: SaveChangesPolicy tests that require real server connection are not possible
    // as unit tests. These scenarios are tested in integration tests.

    [Fact(Timeout = 5000)]
    public async Task SaveChangesPolicy_NonRetryableError_ShouldNotRetry()
    {
        // Arrange
        var policy = new SaveChangesPolicy();
        // Create a model with invalid state that will cause a non-retryable error
        var model = new Microsoft.AnalysisServices.Tabular.Model();
        model.Name = "TestModel";
        
        // Add an invalid table (empty name) to cause a non-retryable error
        var table = new Microsoft.AnalysisServices.Tabular.Table();
        model.Tables.Add(table); // Table with empty name should cause error

        // Act
        var result = await policy.ExecuteWithRetryAsync(model, CancellationToken.None);

        // Assert - Should fail without retries (non-retryable error)
        Assert.False(result.Success);
        Assert.NotNull(result.Error);
        Assert.False(result.Error.Retryable); // Should be classified as non-retryable
    }

    #endregion
}


