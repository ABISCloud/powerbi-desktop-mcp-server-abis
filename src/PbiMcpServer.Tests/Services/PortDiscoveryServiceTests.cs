using System.IO;
using System.Text;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Services;

/// <summary>
/// Unit tests for PortDiscoveryService - workspace folder is the source of truth
/// </summary>
public class PortDiscoveryServiceTests : IDisposable
{
    private readonly string _tempWorkspaceDir;
    private readonly string _tempTestFileDir;
    private readonly PortDiscoveryService _service;
    private readonly PortDiscoveryService? _realService;
    private readonly string _originalWorkspacePath;
    private readonly bool _hasRealWorkspace;

    public PortDiscoveryServiceTests()
    {
        // Create temporary directories for testing
        _tempWorkspaceDir = Path.Combine(Path.GetTempPath(), $"PbiMcpTest_{Guid.NewGuid()}");
        _tempTestFileDir = Path.Combine(Path.GetTempPath(), $"PbiMcpTestFiles_{Guid.NewGuid()}");
        
        Directory.CreateDirectory(_tempWorkspaceDir);
        Directory.CreateDirectory(_tempTestFileDir);
        
        // Store original workspace path environment variable if it exists
        _originalWorkspacePath = Environment.GetEnvironmentVariable("PBI_WORKSPACE_PATH") ?? string.Empty;
        
        // Check if there's a real Power BI Desktop workspace with open files
        var realWorkspacePath = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Microsoft\Power BI Desktop\AnalysisServicesWorkspaces");
        _hasRealWorkspace = Directory.Exists(realWorkspacePath) && 
                           Directory.GetDirectories(realWorkspacePath).Length > 0;
        
        // Create service with test workspace path override (for mock tests)
        _service = new PortDiscoveryService(workspacePathOverride: _tempWorkspaceDir);
        
        // Create service for real workspace testing (if available)
        if (_hasRealWorkspace)
        {
            _realService = new PortDiscoveryService(); // Uses default workspace path
        }
    }

    public void Dispose()
    {
        // Cleanup
        if (Directory.Exists(_tempWorkspaceDir))
        {
            Directory.Delete(_tempWorkspaceDir, true);
        }
        if (Directory.Exists(_tempTestFileDir))
        {
            Directory.Delete(_tempTestFileDir, true);
        }
    }

    [Fact(Timeout = 5000)]
    public void GetAllPortInfo_ShouldIdentifyWorkspacePath()
    {
        // Try real workspace first if available
        if (_hasRealWorkspace && _realService != null)
        {
            var realPortInfos = _realService.GetAllPortInfo();
            if (realPortInfos.Any())
            {
                // Found real workspace - test with real data
                var realPort = realPortInfos.First();
                Assert.NotNull(realPort);
                Assert.NotNull(realPort.WorkspacePath);
                Assert.True(Directory.Exists(realPort.WorkspacePath), $"Workspace path should exist: {realPort.WorkspacePath}");
                // Note: File path properties removed - workspace folder is the source of truth
                
                return; // Test passed with real data
            }
        }
        
        // Fallback to mock test if no real workspace found
        // Arrange
        var workspacePath = Path.Combine(_tempWorkspaceDir, "Workspace_Test1");
        Directory.CreateDirectory(workspacePath);
        
        var portFile = Path.Combine(workspacePath, "Data", "msmdsrv.port.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(portFile)!);
        File.WriteAllText(portFile, "50351", Encoding.Unicode);

        // Act
        var portInfos = _service.GetAllPortInfo();

        // Assert
        var matchingPort = portInfos.FirstOrDefault(p => p.Port == 50351);
        Assert.NotNull(matchingPort);
        Assert.Equal(workspacePath, matchingPort.WorkspacePath);
        // Note: File path properties removed - workspace folder is the source of truth
    }

    [Fact(Timeout = 5000)]
    public void GetAllPortInfo_ShouldIdentifyWorkspacePathForPBIP()
    {
        // Arrange
        var workspacePath = Path.Combine(_tempWorkspaceDir, "Workspace_Test2");
        Directory.CreateDirectory(workspacePath);
        
        var portFile = Path.Combine(workspacePath, "Data", "msmdsrv.port.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(portFile)!);
        File.WriteAllText(portFile, "50352", Encoding.Unicode);

        // Act
        var portInfos = _service.GetAllPortInfo();

        // Assert
        var matchingPort = portInfos.FirstOrDefault(p => p.Port == 50352);
        Assert.NotNull(matchingPort);
        Assert.Equal(workspacePath, matchingPort.WorkspacePath);
        // Note: File path properties removed - workspace folder is the source of truth
    }

    [Fact(Timeout = 5000)]
    public void GetAllPortInfo_ShouldIdentifyWorkspacePath_FilePathsNotExtracted()
    {
        // Arrange
        var workspacePath = Path.Combine(_tempWorkspaceDir, "Workspace_Test6");
        Directory.CreateDirectory(workspacePath);
        
        var portFile = Path.Combine(workspacePath, "Data", "msmdsrv.port.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(portFile)!);
        File.WriteAllText(portFile, "50356", Encoding.Unicode);

        // Act
        var portInfos = _service.GetAllPortInfo();

        // Assert
        var matchingPort = portInfos.FirstOrDefault(p => p.Port == 50356);
        Assert.NotNull(matchingPort);
        Assert.Equal(workspacePath, matchingPort.WorkspacePath);
        // Workspace folder IS the source of truth - file path properties were removed (deprecated)
    }


}

