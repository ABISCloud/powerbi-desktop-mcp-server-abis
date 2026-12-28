using System;
using System.Threading.Tasks;
using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Services.Connection;

/// <summary>
/// Manages persistent TOM Server connections with auto-reconnect
/// </summary>
public class TomConnectionManager : IDisposable
{
    private Microsoft.AnalysisServices.Tabular.Server? _server;
    private string? _connectionString;
    private readonly object _lock = new();
    private bool _disposed = false;
    
    // Connection state cache with 5-second TTL
    private bool? _lastConnectionState;
    private DateTime _lastConnectionCheck = DateTime.MinValue;
    private readonly TimeSpan _connectionCacheTtl = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Gets or sets the current connection target, as host:port on this machine.
    /// Setting anything other than a loopback endpoint throws: every caller — pbi_connect, the legacy
    /// connect capability, auto-connect from the cached config — passes through here, so this is where
    /// "local Power BI Desktop only" is enforced. See <see cref="LocalEndpoint"/>.
    /// </summary>
    public virtual string? ConnectionString
    {
        get => _connectionString;
        set
        {
            if (!string.IsNullOrEmpty(value))
            {
                if (!LocalEndpoint.TryNormalize(value, out var local))
                {
                    throw new ArgumentException(
                        $"'{value}' is not a Power BI Desktop endpoint on this machine. {LocalEndpoint.Guidance}",
                        nameof(value));
                }

                value = local;
            }

            lock (_lock)
            {
                if (_connectionString != value)
                {
                    Disconnect();
                    _connectionString = value;
                    // Invalidate connection state cache
                    _lastConnectionState = null;
                    _lastConnectionCheck = DateTime.MinValue;
                }
            }
        }
    }

    /// <summary>
    /// Gets a connected Server instance, reconnecting if necessary
    /// </summary>
    public virtual Microsoft.AnalysisServices.Tabular.Server GetServer()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(TomConnectionManager));

        lock (_lock)
        {
            // If server is already set and has databases, return it even if Connected is false
            // This allows tests to set _server via reflection without requiring actual connection
            if (_server != null && _server.Databases.Count > 0)
            {
                return _server;
            }
            
            if (_server == null || !_server.Connected)
            {
                Connect();
            }

            return _server!;
        }
    }

    /// <summary>
    /// Connects to the Analysis Services instance
    /// </summary>
    private void Connect()
    {
        if (string.IsNullOrEmpty(_connectionString))
            throw new InvalidOperationException("Connection string not set. Use the 'ensure_connected' tool to auto-discover and connect, or 'connect_model' to connect to a specific port.");

        Disconnect();

        _server = new Microsoft.AnalysisServices.Tabular.Server();
        // Use timeout to prevent hanging on stale ports
        var connectTask = Task.Run(() => _server.Connect(_connectionString));
        if (!connectTask.Wait(TimeSpan.FromSeconds(2)))
        {
            // Dispose the potentially-hung server object to prevent resource leaks
            try 
            { 
                _server?.Dispose(); 
            } 
            catch 
            { 
                // Ignore disposal errors
            }
            _server = null;
            throw new TimeoutException($"Connection to {_connectionString} timed out after 2 seconds (port may be stale)");
        }
    }

    /// <summary>
    /// Disconnects from the server
    /// </summary>
    public void Disconnect()
    {
        if (_server != null)
        {
            try
            {
                if (_server.Connected)
                    _server.Disconnect();
            }
            catch
            {
                // Ignore disconnect errors
            }
            finally
            {
                _server?.Dispose();
                _server = null;
            }
        }
        
        // Invalidate connection state cache
        _lastConnectionState = null;
        _lastConnectionCheck = DateTime.MinValue;
    }

    /// <summary>
    /// Gets the database by name
    /// </summary>
    public Database? GetDatabase(string databaseName = "Model")
    {
        var server = GetServer();
        return server.Databases.Cast<Database>()
            .FirstOrDefault(d => d.Name == databaseName);
    }

    /// <summary>
    /// Tests the connection
    /// </summary>
    public virtual bool TestConnection()
    {
        // Check cache first
        lock (_lock)
        {
            if (_lastConnectionState.HasValue && (DateTime.UtcNow - _lastConnectionCheck) < _connectionCacheTtl)
            {
                return _lastConnectionState.Value;
            }
        }
        
        // Test actual connection
        bool isConnected;
        try
        {
            var server = GetServer();
            isConnected = server.Connected && server.Databases.Count > 0;
        }
        catch
        {
            isConnected = false;
        }
        
        // Update cache
        lock (_lock)
        {
            _lastConnectionState = isConnected;
            _lastConnectionCheck = DateTime.UtcNow;
        }
        
        return isConnected;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            Disconnect();
            _disposed = true;
        }
    }
}

