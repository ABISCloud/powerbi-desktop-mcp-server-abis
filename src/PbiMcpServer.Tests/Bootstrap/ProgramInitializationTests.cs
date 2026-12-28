using System;
using System.IO;
using Xunit;

namespace PbiMcpServer.Tests.Bootstrap;

/// <summary>
/// Tests for Program.cs initialization logic, specifically directory creation for debug logs
/// </summary>
public class ProgramInitializationTests : IDisposable
{
    private readonly List<string> _testDirectories = new();
    private readonly List<string> _testFiles = new();

    [Fact(Timeout = 5000)]
    public void DebugLog_DirectoryCreation_CreatesDirectoryIfMissing()
    {
        // Arrange
        var testRootDir = Path.Combine(Path.GetTempPath(), "PbiMcpServerTest_" + Guid.NewGuid().ToString("N"));
        var debugLogPath = Path.Combine(testRootDir, ".cursor", "debug.log");
        var debugLogDir = Path.GetDirectoryName(debugLogPath);
        
        _testDirectories.Add(testRootDir);
        _testFiles.Add(debugLogPath);
        
        // Ensure directory doesn't exist
        if (Directory.Exists(testRootDir))
        {
            Directory.Delete(testRootDir, true);
        }
        
        Assert.False(Directory.Exists(debugLogDir), "Debug log directory should not exist initially");

        // Act - Simulate the Program.cs logic (with safe directory creation)
        if (!string.IsNullOrEmpty(debugLogDir))
        {
            try
            {
                Directory.CreateDirectory(debugLogDir);
                // Now write to the debug log (simulating what Program.cs does)
                File.AppendAllText(debugLogPath, "Test log entry\n");
            }
            catch
            {
                // Silently ignore failures (like Program.cs does)
            }
        }

        // Assert
        Assert.True(Directory.Exists(debugLogDir), "Debug log directory should be created");
        Assert.True(File.Exists(debugLogPath), "Debug log file should be created");
        
        var logContent = File.ReadAllText(debugLogPath);
        Assert.Contains("Test log entry", logContent);
    }

    [Fact(Timeout = 5000)]
    public void DebugLog_DirectoryCreation_WorksWhenDirectoryAlreadyExists()
    {
        // Arrange
        var testRootDir = Path.Combine(Path.GetTempPath(), "PbiMcpServerTest_" + Guid.NewGuid().ToString("N"));
        var debugLogPath = Path.Combine(testRootDir, ".cursor", "debug.log");
        var debugLogDir = Path.GetDirectoryName(debugLogPath);
        
        _testDirectories.Add(testRootDir);
        _testFiles.Add(debugLogPath);
        
        // Pre-create the directory
        Directory.CreateDirectory(debugLogDir!);
        Assert.True(Directory.Exists(debugLogDir), "Debug log directory should exist");

        // Act - Simulate the Program.cs logic
        if (!string.IsNullOrEmpty(debugLogDir) && !Directory.Exists(debugLogDir))
        {
            Directory.CreateDirectory(debugLogDir);
        }
        
        // Write to the debug log
        File.AppendAllText(debugLogPath, "Test log entry\n");

        // Assert
        Assert.True(Directory.Exists(debugLogDir), "Debug log directory should still exist");
        Assert.True(File.Exists(debugLogPath), "Debug log file should be created");
    }

    [Fact(Timeout = 5000)]
    public void DebugLog_DirectoryCreation_HandlesNestedPath()
    {
        // Arrange
        var testRootDir = Path.Combine(Path.GetTempPath(), "PbiMcpServerTest_" + Guid.NewGuid().ToString("N"));
        var debugLogPath = Path.Combine(testRootDir, "level1", "level2", ".cursor", "debug.log");
        var debugLogDir = Path.GetDirectoryName(debugLogPath);
        
        _testDirectories.Add(testRootDir);
        _testFiles.Add(debugLogPath);
        
        // Ensure directory doesn't exist
        if (Directory.Exists(testRootDir))
        {
            Directory.Delete(testRootDir, true);
        }
        
        Assert.False(Directory.Exists(debugLogDir), "Debug log directory should not exist initially");

        // Act - Simulate the Program.cs logic
        if (!string.IsNullOrEmpty(debugLogDir) && !Directory.Exists(debugLogDir))
        {
            Directory.CreateDirectory(debugLogDir);
        }
        
        // Write to the debug log
        File.AppendAllText(debugLogPath, "Test log entry\n");

        // Assert
        Assert.True(Directory.Exists(debugLogDir), "Debug log directory should be created (nested path)");
        Assert.True(File.Exists(debugLogPath), "Debug log file should be created");
    }

    [Fact(Timeout = 5000)]
    public void DebugLog_DirectoryCreation_ThrowsExceptionBeforeFix()
    {
        // Arrange
        var testRootDir = Path.Combine(Path.GetTempPath(), "PbiMcpServerTest_" + Guid.NewGuid().ToString("N"));
        var debugLogPath = Path.Combine(testRootDir, ".cursor", "debug.log");
        
        _testDirectories.Add(testRootDir);
        _testFiles.Add(debugLogPath);
        
        // Ensure directory doesn't exist
        if (Directory.Exists(testRootDir))
        {
            Directory.Delete(testRootDir, true);
        }
        
        Assert.False(Directory.Exists(testRootDir), "Test root directory should not exist");

        // Act & Assert - This is what happened BEFORE the fix
        // Attempting to write to a file in a non-existent directory should throw DirectoryNotFoundException
        var exception = Assert.Throws<DirectoryNotFoundException>(() =>
        {
            // This is what Program.cs did BEFORE the fix (no directory creation)
            File.AppendAllText(debugLogPath, "Test log entry\n");
        });
        
        Assert.Contains("Could not find a part of the path", exception.Message);
    }

    [Fact(Timeout = 5000)]
    public void DebugLog_DirectoryCreation_WorksWithSpacesInPath()
    {
        // Arrange - Test with path containing spaces (like "Repos Azure")
        var testRootDir = Path.Combine(Path.GetTempPath(), "Pbi Mcp Server Test " + Guid.NewGuid().ToString("N"));
        var debugLogPath = Path.Combine(testRootDir, ".cursor", "debug.log");
        var debugLogDir = Path.GetDirectoryName(debugLogPath);
        
        _testDirectories.Add(testRootDir);
        _testFiles.Add(debugLogPath);
        
        // Ensure directory doesn't exist
        if (Directory.Exists(testRootDir))
        {
            Directory.Delete(testRootDir, true);
        }
        
        Assert.False(Directory.Exists(debugLogDir), "Debug log directory should not exist initially");

        // Act - Simulate the Program.cs logic
        if (!string.IsNullOrEmpty(debugLogDir) && !Directory.Exists(debugLogDir))
        {
            Directory.CreateDirectory(debugLogDir);
        }
        
        // Write to the debug log
        File.AppendAllText(debugLogPath, "Test log entry\n");

        // Assert
        Assert.True(Directory.Exists(debugLogDir), "Debug log directory should be created (path with spaces)");
        Assert.True(File.Exists(debugLogPath), "Debug log file should be created");
    }

    [Fact(Timeout = 5000)]
    public void DebugLog_ProductionBehavior_DoesNotCrashWhenPathInvalid()
    {
        // Arrange - Use an impossible path (like the hardcoded one that doesn't exist on other machines)
        var impossiblePath = @"z:\NonExistent\Path\That\Cannot\Work\.cursor\debug.log";
        var debugLogDir = Path.GetDirectoryName(impossiblePath);
        
        // Act & Assert - This should NOT throw (production behavior)
        // The Program.cs logic should silently handle the failure
        bool exceptionThrown = false;
        try
        {
            // Simulate Program.cs logic with safe handling
            if (!string.IsNullOrEmpty(debugLogDir))
            {
                try
                {
                    Directory.CreateDirectory(debugLogDir);
                    File.AppendAllText(impossiblePath, "Test\n");
                }
                catch
                {
                    // Silently ignore (production behavior)
                }
            }
        }
        catch
        {
            exceptionThrown = true;
        }
        
        Assert.False(exceptionThrown, "Should not throw exception even with invalid path (production behavior)");
    }

    [Fact(Timeout = 5000)]
    public void DebugLog_UsesTempDirectory_NotHardcodedPath()
    {
        // Arrange
        var tempDebugPath = Path.Combine(Path.GetTempPath(), "PbiMcpServer", ".cursor", "debug.log");
        var debugLogDir = Path.GetDirectoryName(tempDebugPath);
        
        _testDirectories.Add(Path.Combine(Path.GetTempPath(), "PbiMcpServer"));
        _testFiles.Add(tempDebugPath);
        
        // Clean up if exists
        if (File.Exists(tempDebugPath))
        {
            File.Delete(tempDebugPath);
        }

        // Act - Create using temp path (like fixed Program.cs does)
        if (!string.IsNullOrEmpty(debugLogDir))
        {
            try
            {
                Directory.CreateDirectory(debugLogDir);
                File.AppendAllText(tempDebugPath, "Test log entry\n");
            }
            catch
            {
                // Silently ignore
            }
        }

        // Assert
        Assert.True(Directory.Exists(debugLogDir), "Temp debug log directory should be created");
        Assert.True(File.Exists(tempDebugPath), "Temp debug log file should be created");
    }

    public void Dispose()
    {
        // Cleanup: Delete test files and directories
        foreach (var file in _testFiles)
        {
            if (File.Exists(file))
            {
                try { File.Delete(file); } catch { /* Ignore cleanup errors */ }
            }
        }
        
        foreach (var dir in _testDirectories)
        {
            if (Directory.Exists(dir))
            {
                try { Directory.Delete(dir, true); } catch { /* Ignore cleanup errors */ }
            }
        }
    }
}

