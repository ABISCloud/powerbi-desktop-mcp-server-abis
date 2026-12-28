using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Connection;

/// <summary>
/// Detects and manages complementary MCP servers (e.g., Maxim's Power BI MCP server)
/// Provides execution decisions with fallback recommendations
/// </summary>
public class ComplementaryServerDetector
{
    private readonly FileLogger? _logger;
    private bool? _maximServerAvailable;
    private Dictionary<string, bool>? _maximCapabilitySupport;
    private readonly object _lockObject = new();

    private readonly string _claudeConfigPath;

    /// <param name="logger">Optional file logger.</param>
    /// <param name="claudeConfigPath">
    /// Claude Desktop config file to read. Defaults to the signed-in user's own file; tests pass a
    /// file in a temporary folder so that they never touch the real one.
    /// </param>
    public ComplementaryServerDetector(FileLogger? logger = null, string? claudeConfigPath = null)
    {
        _logger = logger;
        _claudeConfigPath = claudeConfigPath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Claude",
            "claude_desktop_config.json");
    }

    /// <summary>
    /// Checks if Maxim's Power BI MCP server is available
    /// </summary>
    public async Task<bool> IsMaximServerAvailableAsync()
    {
        if (_maximServerAvailable.HasValue)
            return _maximServerAvailable.Value;

        // Check outside lock to avoid await in lock
        lock (_lockObject)
        {
            if (_maximServerAvailable.HasValue)
                return _maximServerAvailable.Value;
            
            // Set to false initially to prevent re-entry
            _maximServerAvailable = false;
        }

        // Check Claude Desktop config for Maxim's server
        // This is a simplified check - in production, this would query MCP client discovery
        var configPath = _claudeConfigPath;
        
        try
        {
            if (System.IO.File.Exists(configPath))
            {
                var configContent = System.IO.File.ReadAllText(configPath);
                var config = JsonSerializer.Deserialize<JsonElement>(configContent);
                
                if (config.TryGetProperty("mcpServers", out var mcpServers))
                {
                    // Check for common Maxim server identifiers
                    var serverNames = new[] { "powerbi-mcp-server", "maxim-powerbi" };
                    foreach (var serverName in serverNames)
                    {
                        if (mcpServers.TryGetProperty(serverName, out _))
                        {
                            lock (_lockObject)
                            {
                                _maximServerAvailable = true;
                            }
                            if (_logger != null)
                                await _logger.LogInfoAsync($"Maxim's Power BI MCP server detected: {serverName}");
                            return true;
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogWarningAsync($"Error checking for Maxim's server: {ex.Message}");
        }

        lock (_lockObject)
        {
            _maximServerAvailable = false;
        }
        return false;
    }

    /// <summary>
    /// Checks if Maxim's server supports a specific capability
    /// </summary>
    public async Task<bool> DoesMaximSupportCapabilityAsync(string capability)
    {
        if (!await IsMaximServerAvailableAsync())
            return false;

        _maximCapabilitySupport ??= new Dictionary<string, bool>();

        if (_maximCapabilitySupport.ContainsKey(capability))
            return _maximCapabilitySupport[capability];

        // Known capabilities that Maxim's server supports (based on public documentation)
        var maximSupportedCapabilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "powerquery", "data_retrieval", "query_execution",
            "listTables", "listColumns", "listMeasures", "getMeasure",
            "listRelationships", "daxQuery", "createMeasure", "updateMeasure"
        };

        var supports = maximSupportedCapabilities.Contains(capability);
        _maximCapabilitySupport[capability] = supports;

        if (_logger != null)
            await _logger.LogInfoAsync($"Maxim server capability check: {capability} = {supports}");

        return supports;
    }

    /// <summary>
    /// Gets execution decision for a capability
    /// </summary>
    public async Task<CapabilityExecutionDecision> GetExecutionDecisionAsync(string capability)
    {
        var maximAvailable = await IsMaximServerAvailableAsync();
        var maximSupports = await DoesMaximSupportCapabilityAsync(capability);

        if (maximAvailable && maximSupports)
        {
            return new CapabilityExecutionDecision
            {
                UseOurServer = false,
                Recommendation = GetRecommendationForCapability(capability, "maxim_available"),
                ExecutionMethod = "maxim_recommended",
                UserMessage = $"Maxim's Power BI MCP server is available and supports this capability. Consider using it for better performance."
            };
        }
        else if (maximAvailable && !maximSupports)
        {
            return new CapabilityExecutionDecision
            {
                UseOurServer = true,
                Recommendation = GetRecommendationForCapability(capability, "maxim_not_supported"),
                ExecutionMethod = "our_capability",
                UserMessage = $"Using our own capabilities for '{capability}'. Maxim's server is available but does not support this feature. This is one of our specialized capabilities."
            };
        }
        else // Maxim not available
        {
            return new CapabilityExecutionDecision
            {
                UseOurServer = true,
                Recommendation = GetRecommendationForCapability(capability, "maxim_not_available"),
                ExecutionMethod = "tom_fallback",
                UserMessage = $"Executing via TOM fallback. For better capabilities, consider adding Maxim's Power BI MCP server to your Claude Desktop configuration."
            };
        }
    }

    private RecommendationNotification GetRecommendationForCapability(string capability, string scenario)
    {
        var recommendations = new Dictionary<string, Dictionary<string, RecommendationNotification>>
        {
            ["powerquery"] = new Dictionary<string, RecommendationNotification>
            {
                ["maxim_available"] = new RecommendationNotification
                {
                    Message = "Maxim's Power BI MCP server is available and supports Power Query M operations. Consider using it for better Power Query M support.",
                    Capabilities = new[] { "Power Query M operations", "M code validation", "Query folding analysis" },
                    ConfigurationUrl = "https://github.com/maxanatsko/pbi-desktop-mcp-public"
                },
                ["maxim_not_supported"] = new RecommendationNotification
                {
                    Message = "Using our own Power Query M capabilities. Maxim's server is available but does not support this Power Query M feature. This is one of our specialized capabilities.",
                    Capabilities = new[] { "Power Query M operations", "M code validation", "Query folding analysis" },
                    ConfigurationUrl = null
                },
                ["maxim_not_available"] = new RecommendationNotification
                {
                    Message = "For better Power Query M support, consider adding Maxim's Power BI MCP server to your Claude Desktop configuration.",
                    Capabilities = new[] { "Power Query M operations", "M code validation", "Query folding analysis" },
                    ConfigurationUrl = "https://github.com/maxanatsko/pbi-desktop-mcp-public"
                }
            },
            ["data_retrieval"] = new Dictionary<string, RecommendationNotification>
            {
                ["maxim_available"] = new RecommendationNotification
                {
                    Message = "Maxim's Power BI MCP server is available and optimized for data retrieval. Consider using it for faster data retrieval.",
                    Capabilities = new[] { "Fast data retrieval", "DAX query execution", "Query optimization" },
                    ConfigurationUrl = "https://github.com/maxanatsko/pbi-desktop-mcp-public"
                },
                ["maxim_not_supported"] = new RecommendationNotification
                {
                    Message = "Using our own data retrieval capabilities. Maxim's server is available but does not support this data retrieval feature. This is one of our specialized capabilities.",
                    Capabilities = new[] { "Fast data retrieval", "DAX query execution", "Query optimization" },
                    ConfigurationUrl = null
                },
                ["maxim_not_available"] = new RecommendationNotification
                {
                    Message = "For optimized data retrieval and query execution, consider adding Maxim's Power BI MCP server.",
                    Capabilities = new[] { "Fast data retrieval", "DAX query execution", "Query optimization" },
                    ConfigurationUrl = "https://github.com/maxanatsko/pbi-desktop-mcp-public"
                }
            }
        };

        return recommendations.GetValueOrDefault(capability)?.GetValueOrDefault(scenario)
            ?? new RecommendationNotification { Message = "No specific recommendation available." };
    }
}

/// <summary>
/// Execution decision for a capability
/// </summary>
public class CapabilityExecutionDecision
{
    public bool UseOurServer { get; set; }
    public RecommendationNotification Recommendation { get; set; } = new();
    public string ExecutionMethod { get; set; } = string.Empty; // "maxim_recommended", "our_capability", "tom_fallback"
    public string UserMessage { get; set; } = string.Empty;
}

/// <summary>
/// Recommendation notification for user
/// </summary>
public class RecommendationNotification
{
    public string Message { get; set; } = string.Empty;
    public string? RecommendedServer { get; set; }
    public string[] Capabilities { get; set; } = Array.Empty<string>();
    public string? ConfigurationUrl { get; set; }
    public JsonElement? ConfigurationExample { get; set; }
}

