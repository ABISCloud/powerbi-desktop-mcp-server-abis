using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Services;

/// <summary>
/// Unit tests for ComplementaryServerDetector service
/// Tests Maxim server detection and execution decision logic
/// </summary>
public class ComplementaryServerDetectorTests : IDisposable
{
    // Every test works on a config file in its own temporary folder. The detector's default path is
    // the signed-in user's real Claude Desktop config, which a test must never write or delete.
    private readonly string _testDirectory;
    private readonly string _testConfigPath;
    private readonly FileLogger? _logger;

    public ComplementaryServerDetectorTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), "PbiMcpServerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDirectory);
        _testConfigPath = Path.Combine(_testDirectory, "claude_desktop_config.json");

        _logger = new FileLogger();
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_testDirectory))
                Directory.Delete(_testDirectory, recursive: true);
        }
        catch
        {
            // Ignore cleanup errors
        }
    }

    private ComplementaryServerDetector CreateDetector() => new(_logger, _testConfigPath);

    private Task WriteConfigAsync(string serverName) =>
        File.WriteAllTextAsync(_testConfigPath, JsonSerializer.Serialize(new
        {
            mcpServers = new Dictionary<string, object>
            {
                [serverName] = new { command = "C:\\Path\\To\\Server.exe", args = Array.Empty<string>() }
            }
        }));

    [Fact(Timeout = 5000)]
    public async Task IsMaximServerAvailableAsync_WhenConfigListsTheServer_ReturnsTrue()
    {
        await WriteConfigAsync("powerbi-mcp-server");

        Assert.True(await CreateDetector().IsMaximServerAvailableAsync());
    }

    [Fact(Timeout = 5000)]
    public async Task IsMaximServerAvailableAsync_WhenConfigListsOnlyThisServer_ReturnsFalse()
    {
        // The name this server's own install guide uses must not be taken for another vendor's server.
        await WriteConfigAsync("powerbi-desktop-mcp-server-abis-sidecar");

        Assert.False(await CreateDetector().IsMaximServerAvailableAsync());
    }

    [Fact(Timeout = 5000)]
    public async Task IsMaximServerAvailableAsync_WhenConfigDoesNotExist_ReturnsFalse()
    {
        Assert.False(await CreateDetector().IsMaximServerAvailableAsync());
    }

    [Fact(Timeout = 5000)]
    public async Task GetExecutionDecisionAsync_WhenMaximAvailableAndSupports_RecommendsMaxim()
    {
        await WriteConfigAsync("powerbi-mcp-server");

        var decision = await CreateDetector().GetExecutionDecisionAsync("data_retrieval");

        Assert.False(decision.UseOurServer);
        Assert.Contains("Maxim", decision.UserMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 5000)]
    public async Task GetExecutionDecisionAsync_WhenMaximAvailableButNotSupports_UsesOurCapability()
    {
        // "lineage_analysis" is not in the known supported capabilities list
        await WriteConfigAsync("powerbi-mcp-server");

        var decision = await CreateDetector().GetExecutionDecisionAsync("lineage_analysis");

        Assert.True(decision.UseOurServer);
        Assert.Equal("our_capability", decision.ExecutionMethod);
        Assert.Contains("capabilities", decision.UserMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 5000)]
    public async Task GetExecutionDecisionAsync_WhenMaximNotAvailable_UsesFallback()
    {
        var detector = CreateDetector();

        // Act
        var decision = await detector.GetExecutionDecisionAsync("powerquery");

        // Assert
        Assert.True(decision.UseOurServer);
        Assert.Equal("tom_fallback", decision.ExecutionMethod);
        Assert.Contains("TOM fallback", decision.UserMessage);
        Assert.NotNull(decision.Recommendation.ConfigurationUrl);
    }
}

