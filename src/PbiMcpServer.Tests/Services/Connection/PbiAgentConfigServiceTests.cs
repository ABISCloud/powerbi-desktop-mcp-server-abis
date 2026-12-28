using System.Text.Json;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Services.Connection;

public class PbiAgentConfigServiceTests : IDisposable
{
    private readonly string _tempDir;

    public PbiAgentConfigServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "pbi_agent_config_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    private PbiAgentConfigService CreateService() => new(logger: null, baseMetafilesPathOverride: _tempDir);

    private void WriteConfig(string workspaceId, object config)
    {
        var wsDir = Path.Combine(_tempDir, workspaceId);
        Directory.CreateDirectory(wsDir);
        File.WriteAllText(
            Path.Combine(wsDir, ".pbiagent-config.json"),
            JsonSerializer.Serialize(config, new JsonSerializerOptions { WriteIndented = true })
        );
    }

    // ── TryReadLatestConfigAsync ────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task TryReadLatestConfigAsync_ShouldReturnNull_WhenMetafilesDirAbsent()
    {
        // Point at a path that doesn't exist
        var svc = new PbiAgentConfigService(logger: null, baseMetafilesPathOverride: Path.Combine(_tempDir, "nonexistent"));
        var result = await svc.TryReadLatestConfigAsync();
        Assert.Null(result);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadLatestConfigAsync_ShouldReturnNull_WhenNoConfigFilesPresent()
    {
        // Create workspace dirs but no .pbiagent-config.json
        Directory.CreateDirectory(Path.Combine(_tempDir, "ws-a"));
        Directory.CreateDirectory(Path.Combine(_tempDir, "ws-b"));

        var result = await CreateService().TryReadLatestConfigAsync();
        Assert.Null(result);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadLatestConfigAsync_ShouldReturnConfig_WhenValidConfigExists()
    {
        WriteConfig("ws-1", new
        {
            version = "1.0.0",
            lastUpdated = "2026-03-11T18:00:00.000Z",
            workspaceId = "ws-1",
            graphId = "graph-1",
            powerBi = new { port = "52963", databaseId = "db-abc" }
        });

        var result = await CreateService().TryReadLatestConfigAsync();

        Assert.NotNull(result);
        Assert.Equal("ws-1", result!.WorkspaceId);
        Assert.Equal("graph-1", result.GraphId);
        Assert.Equal("52963", result.PowerBi?.Port);
        Assert.Equal("db-abc", result.PowerBi?.DatabaseId);
        Assert.Equal("1.0.0", result.Version);
        Assert.NotNull(result.SourcePath);
        Assert.EndsWith(".pbiagent-config.json", result.SourcePath, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadLatestConfigAsync_ShouldReturnMostRecent_WhenMultipleWorkspacesExist()
    {
        WriteConfig("ws-old", new { workspaceId = "ws-old", powerBi = new { port = "11111" } });
        // Brief delay so filesystem timestamps differ
        await Task.Delay(20);
        WriteConfig("ws-new", new { workspaceId = "ws-new", powerBi = new { port = "22222" } });

        // Touch ws-new to ensure it is newest
        var newPath = Path.Combine(_tempDir, "ws-new", ".pbiagent-config.json");
        File.SetLastWriteTimeUtc(newPath, DateTime.UtcNow.AddSeconds(1));

        var result = await CreateService().TryReadLatestConfigAsync();

        Assert.NotNull(result);
        Assert.Equal("22222", result!.PowerBi?.Port);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadLatestConfigAsync_ShouldSkipConfig_WhenPortMissing()
    {
        // No powerBi.port  →  should skip
        WriteConfig("ws-noport", new { workspaceId = "ws-noport", powerBi = new { databaseId = "db-x" } });

        var result = await CreateService().TryReadLatestConfigAsync();
        Assert.Null(result);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadLatestConfigAsync_ShouldSkipConfig_WhenPowerBiBlockAbsent()
    {
        WriteConfig("ws-noblock", new { workspaceId = "ws-noblock", version = "1.0.0" });

        var result = await CreateService().TryReadLatestConfigAsync();
        Assert.Null(result);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadLatestConfigAsync_ShouldSkipInvalid_AndReturnNextValid()
    {
        // Write a broken JSON file first
        var brokenWsDir = Path.Combine(_tempDir, "ws-broken");
        Directory.CreateDirectory(brokenWsDir);
        File.WriteAllText(Path.Combine(brokenWsDir, ".pbiagent-config.json"), "{ not valid json {{");

        await Task.Delay(20);

        WriteConfig("ws-good", new { workspaceId = "ws-good", powerBi = new { port = "9999" } });
        // Ensure ws-good is newer so it's first in order
        File.SetLastWriteTimeUtc(
            Path.Combine(_tempDir, "ws-good", ".pbiagent-config.json"),
            DateTime.UtcNow.AddSeconds(2));

        var result = await CreateService().TryReadLatestConfigAsync();

        // Should return the valid one
        Assert.NotNull(result);
        Assert.Equal("9999", result!.PowerBi?.Port);
    }

    // ── TryReadConfigAsync (workspace-specific) ─────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task TryReadConfigAsync_ShouldReturnNull_WhenFileAbsent()
    {
        Directory.CreateDirectory(Path.Combine(_tempDir, "ws-empty"));
        var result = await CreateService().TryReadConfigAsync("ws-empty");
        Assert.Null(result);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadConfigAsync_ShouldReturnConfig_WhenFileExists()
    {
        WriteConfig("ws-target", new
        {
            workspaceId = "ws-target",
            graphId = "g-xyz",
            powerBi = new { port = "43210", databaseId = "db-999" }
        });

        var result = await CreateService().TryReadConfigAsync("ws-target");

        Assert.NotNull(result);
        Assert.Equal("ws-target", result!.WorkspaceId);
        Assert.Equal("g-xyz", result.GraphId);
        Assert.Equal("43210", result.PowerBi?.Port);
        Assert.Equal("db-999", result.PowerBi?.DatabaseId);
        Assert.NotNull(result.SourcePath);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadConfigAsync_ShouldReturnNull_WhenWorkspaceDirAbsent()
    {
        var result = await CreateService().TryReadConfigAsync("ws-does-not-exist");
        Assert.Null(result);
    }

    [Fact(Timeout = 5000)]
    public async Task TryReadConfigAsync_ShouldReturnNull_WhenJsonInvalid()
    {
        var wsDir = Path.Combine(_tempDir, "ws-corrupt");
        Directory.CreateDirectory(wsDir);
        File.WriteAllText(Path.Combine(wsDir, ".pbiagent-config.json"), "%%% garbage %%%");

        var result = await CreateService().TryReadConfigAsync("ws-corrupt");
        Assert.Null(result);
    }
}
