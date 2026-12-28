using System.Text.Json;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Abis;

namespace PbiMcpServer.Services.Connection;

/// <summary>
/// Reads and manages .pbiagent-config.json from ABIS workspace metafiles.
/// This config caches the last known Power BI Desktop connection (port + databaseId)
/// and is used for fast reconnection without full port discovery.
///
/// File location: %APPDATA%/app_abis_desktop/metafiles/{workspaceId}/.pbiagent-config.json
/// </summary>
public class PbiAgentConfigService
{
    private readonly FileLogger? _logger;
    private readonly string _baseMetafilesPath;

    public PbiAgentConfigService(FileLogger? logger = null, string? baseMetafilesPathOverride = null)
    {
        _logger = logger;
        _baseMetafilesPath = string.IsNullOrWhiteSpace(baseMetafilesPathOverride)
            ? AbisMetafilesFolder.Root
            : baseMetafilesPathOverride;
    }

    /// <summary>
    /// Tries to find and read the most recent .pbiagent-config.json across all workspaces.
    /// Returns null if no config file exists or all are unparseable.
    /// </summary>
    public async Task<PbiAgentConfig?> TryReadLatestConfigAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_baseMetafilesPath))
            return null;

        try
        {
            var configFiles = Directory.EnumerateDirectories(_baseMetafilesPath)
                .Select(wsDir => Path.Combine(wsDir, ".pbiagent-config.json"))
                .Where(File.Exists)
                .Select(path => new { Path = path, LastWrite = File.GetLastWriteTimeUtc(path) })
                .OrderByDescending(f => f.LastWrite)
                .ToList();

            if (configFiles.Count == 0)
                return null;

            foreach (var configFile in configFiles)
            {
                try
                {
                    var json = await File.ReadAllTextAsync(configFile.Path, cancellationToken);
                    var config = JsonSerializer.Deserialize<PbiAgentConfig>(json, new JsonSerializerOptions
                    {
                        PropertyNameCaseInsensitive = true
                    });

                    if (config?.PowerBi?.Port != null)
                    {
                        config.SourcePath = configFile.Path;
                        if (_logger != null)
                            await _logger.LogInfoAsync($"[PbiAgentConfig] Loaded config from {configFile.Path}: port={config.PowerBi.Port}, updated={config.LastUpdated}");
                        return config;
                    }
                }
                catch (Exception ex)
                {
                    if (_logger != null)
                        await _logger.LogWarningAsync($"[PbiAgentConfig] Failed to parse {configFile.Path}: {ex.Message}");
                }
            }
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogWarningAsync($"[PbiAgentConfig] Error scanning metafiles: {ex.Message}");
        }

        return null;
    }

    /// <summary>
    /// Reads config for a specific workspace ID.
    /// </summary>
    public async Task<PbiAgentConfig?> TryReadConfigAsync(string workspaceId, CancellationToken cancellationToken = default)
    {
        var configPath = Path.Combine(_baseMetafilesPath, workspaceId, ".pbiagent-config.json");
        if (!File.Exists(configPath))
            return null;

        try
        {
            var json = await File.ReadAllTextAsync(configPath, cancellationToken);
            var config = JsonSerializer.Deserialize<PbiAgentConfig>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });

            if (config != null)
                config.SourcePath = configPath;

            return config;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogWarningAsync($"[PbiAgentConfig] Failed to parse {configPath}: {ex.Message}");
            return null;
        }
    }
}

public class PbiAgentConfig
{
    public string? Version { get; set; }
    public string? LastUpdated { get; set; }
    public string? WorkspaceId { get; set; }
    public string? GraphId { get; set; }
    public PbiAgentPowerBiConfig? PowerBi { get; set; }

    /// <summary>
    /// Set at runtime — the file path this config was loaded from.
    /// </summary>
    public string? SourcePath { get; set; }
}

public class PbiAgentPowerBiConfig
{
    public string? Port { get; set; }
    public string? DatabaseId { get; set; }
}
