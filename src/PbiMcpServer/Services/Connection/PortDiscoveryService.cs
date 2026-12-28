using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Services.Connection;

/// <summary>
/// Service to discover Power BI Desktop Analysis Services port
/// </summary>
public class PortDiscoveryService
{
    private const string DefaultWorkspacePath = @"%LOCALAPPDATA%\Microsoft\Power BI Desktop\AnalysisServicesWorkspaces";
    private const string PortFileName = @"Data\msmdsrv.port.txt";
    private readonly FileLogger? _logger;
    private readonly string? _workspacePathOverride;
    
    // Port info cache with 10-second TTL
    private List<PortInfo>? _cachedPortInfo;
    private DateTime _cacheTime = DateTime.MinValue;
    private readonly TimeSpan _cacheTtl = TimeSpan.FromSeconds(10);
    private readonly object _cacheLock = new();

    public PortDiscoveryService(FileLogger? logger = null, string? workspacePathOverride = null)
    {
        _logger = logger;
        _workspacePathOverride = workspacePathOverride;
    }

    private string WorkspacePath => _workspacePathOverride ?? DefaultWorkspacePath;

    /// <summary>
    /// Discovers the Power BI Desktop Analysis Services port
    /// </summary>
    /// <returns>Connection string like "localhost:PORT" or null if not found</returns>
    public virtual string? DiscoverPort()
    {
        // Use cached port info if available (GetAllPortInfo returns most recent first)
        var allPorts = GetAllPortInfo();
        return allPorts.FirstOrDefault()?.Server;
    }

    /// <summary>
    /// Gets all available workspace ports
    /// </summary>
    public List<string> GetAllPorts()
    {
        var ports = new List<string>();
        var workspaceDir = Environment.ExpandEnvironmentVariables(WorkspacePath);
        
        if (!Directory.Exists(workspaceDir))
            return ports;

        var workspaces = Directory.GetDirectories(workspaceDir);
        foreach (var workspace in workspaces)
        {
            var portFile = Path.Combine(workspace, PortFileName);
            if (File.Exists(portFile))
            {
                // Power BI Desktop writes port file as UTF-16 (Unicode)
                var portText = File.ReadAllText(portFile, System.Text.Encoding.Unicode).Trim();
                if (int.TryParse(portText, out var port) && port > 0)
                {
                    ports.Add($"localhost:{port}");
                }
            }
        }

        return ports;
    }

    /// <summary>
    /// Gets detailed information about all available Power BI Desktop instances
    /// </summary>
    public virtual List<PortInfo> GetAllPortInfo()
    {
        // Check cache first
        lock (_cacheLock)
        {
            if (_cachedPortInfo != null && (DateTime.UtcNow - _cacheTime) < _cacheTtl)
            {
                return _cachedPortInfo;
            }
        }
        
        // Fetch fresh port info
        var portInfos = new List<PortInfo>();
        var workspaceDir = Environment.ExpandEnvironmentVariables(WorkspacePath);
        
        if (!Directory.Exists(workspaceDir))
        {
            // Cache empty result
            lock (_cacheLock)
            {
                _cachedPortInfo = portInfos;
                _cacheTime = DateTime.UtcNow;
            }
            return portInfos;
        }

        var workspaces = Directory.GetDirectories(workspaceDir);
        
        foreach (var workspace in workspaces)
        {
            var portFile = Path.Combine(workspace, PortFileName);
            if (!File.Exists(portFile))
                continue;

            // Power BI Desktop writes port file as UTF-16 (Unicode)
            var portText = File.ReadAllText(portFile, System.Text.Encoding.Unicode).Trim();
            if (!int.TryParse(portText, out var port) || port <= 0)
                continue;

            var server = $"localhost:{port}";
            var lastModified = Directory.GetLastWriteTime(workspace);
            
            // Get database names by connecting via TOM (throws exception if connection fails - error transparency)
            List<string> databases;
            if (!IsLoopbackPortActive(port))
            {
                databases = new List<string>();
            }
            else
            {
                try
                {
                    databases = GetDatabasesForPort(server);
                }
                catch
                {
                    // Port exists but connection failed (not connected) - add with empty databases
                    databases = new List<string>();
                }
            }
            
            // Workspace folder IS the source of truth - no need for PBIX file path
            // The workspace contains the complete expanded TMDL model, DataModel, database.json, etc.
            portInfos.Add(new PortInfo
            {
                Server = server,
                Port = port,
                Databases = databases,
                LastModified = lastModified,
                WorkspacePath = workspace,
                IsConnected = databases.Count > 0
                // Note: File path properties removed - workspace folder is the source of truth
            });
        }

        // Sort by last modified (most recent first)
        var sortedPorts = portInfos.OrderByDescending(p => p.LastModified).ToList();
        
        // Update cache
        lock (_cacheLock)
        {
            _cachedPortInfo = sortedPorts;
            _cacheTime = DateTime.UtcNow;
        }
        
        return sortedPorts;
    }


    /// <summary>
    /// Gets database names for a given port via TOM connection
    /// Throws exception if connection fails (for error transparency)
    /// Uses timeout to prevent hanging on stale ports
    /// </summary>
    private List<string> GetDatabasesForPort(string server)
    {
        using var tomServer = new Server();
        
        // Use timeout to prevent hanging on stale ports (e.g., Power BI Desktop closed but workspace still exists)
        // Connection timeout: 2 seconds (sufficient for local connections, prevents indefinite hangs)
        var connectTask = Task.Run(() => tomServer.Connect(server));
        if (!connectTask.Wait(TimeSpan.FromSeconds(2)))
        {
            throw new TimeoutException($"Connection to {server} timed out after 2 seconds (port may be stale)");
        }
        
        var databases = tomServer.Databases.Cast<Database>()
            .Select(db => db.Name)
            .ToList();
        
        return databases;
    }

    private static bool IsLoopbackPortActive(int port)
    {
        var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
        return listeners.Any(ep =>
            ep.Port == port &&
            (IPAddress.IsLoopback(ep.Address) || ep.Address.Equals(IPAddress.Any) || ep.Address.Equals(IPAddress.IPv6Any)));
    }

}

