using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;

namespace PbiMcpServer.Infrastructure.Robustness;

/// <summary>
/// Desktop Session Guard - Validates that we're still connected to the same Power BI Desktop session
/// before every write operation. Captures (port, databaseName, compatibilityLevel) and validates on each write.
/// </summary>
public class DesktopSessionGuard
{
    private readonly TomConnectionManager _connectionManager;
    private readonly FileLogger? _logger;
    
    private string? _capturedPort;
    private string? _capturedDatabaseName;
    private int? _capturedCompatibilityLevel;
    private bool _sessionInitialized = false;

    public DesktopSessionGuard(TomConnectionManager connectionManager, FileLogger? logger = null)
    {
        _connectionManager = connectionManager;
        _logger = logger;
    }

    /// <summary>
    /// Captures the current session state (port, databaseName, compatibilityLevel)
    /// Should be called after initial connection
    /// </summary>
    public void CaptureSession()
    {
        try
        {
            var server = _connectionManager.GetServer();
            if (!server.Connected)
            {
                throw new InvalidOperationException("Cannot capture session: Server is not connected");
            }

            var database = server.Databases[0];
            var port = _connectionManager.ConnectionString;

            // The server can be connected before a connection string is recorded (auto-discovery and the
            // test harness both set the server up directly). Capturing an empty port here would make the
            // first real connect look like a hostile port change ('' -> 'localhost:54787') and invalidate a
            // perfectly good session on the next write. Stay uninitialized instead and capture once the
            // port is actually known.
            if (string.IsNullOrWhiteSpace(port))
            {
                _sessionInitialized = false;
                _capturedPort = null;
                _capturedDatabaseName = null;
                _capturedCompatibilityLevel = null;

                if (_logger != null)
                {
                    _ = _logger.LogInfoAsync(
                        "DesktopSessionGuard: Connection string not set yet - deferring session capture until the port is known.");
                }
                return;
            }

            _capturedPort = port;
            _capturedDatabaseName = database.Name;
            _capturedCompatibilityLevel = database.CompatibilityLevel;
            _sessionInitialized = true;

            if (_logger != null)
            {
                _ = _logger.LogInfoAsync(
                    $"DesktopSessionGuard: Captured session - Port={_capturedPort}, Database={_capturedDatabaseName}, CompatibilityLevel={_capturedCompatibilityLevel}");
            }
        }
        catch (Exception ex)
        {
            if (_logger != null)
            {
                _ = _logger.LogErrorAsync($"DesktopSessionGuard: Failed to capture session: {ex.Message}", ex);
            }
            throw;
        }
    }

    /// <summary>
    /// Validates that the current session matches the captured session
    /// Throws InvalidOperationException if session has changed
    /// </summary>
    public void ValidateSession()
    {
        if (!_sessionInitialized)
        {
            // First validation - capture session now
            CaptureSession();
            return;
        }

        try
        {
            var server = _connectionManager.GetServer();
            if (!server.Connected)
            {
                InvalidateSession();
                throw new InvalidOperationException(
                    "DesktopSessionGuard: Desktop disconnected. Session invalidated.");
            }

            var database = server.Databases[0];
            var currentPort = _connectionManager.ConnectionString;
            var currentDatabaseName = database.Name;
            var currentCompatibilityLevel = database.CompatibilityLevel;

            // Nothing meaningful was captured (the port was unknown at capture time) - adopt the current
            // session now rather than reporting a port change against a placeholder.
            if (string.IsNullOrWhiteSpace(_capturedPort))
            {
                CaptureSession();
                return;
            }

            // A cleared connection string means a reconnect is in flight, not a different Desktop instance;
            // there is nothing to compare against, so leave the captured session intact.
            if (string.IsNullOrWhiteSpace(currentPort))
                return;

            // Validate port. Compare normalized values: callers hand us either a bare port ("54787") or a
            // full server string ("localhost:54787") for the same instance, and the raw comparison flagged
            // that as a session change.
            if (!string.Equals(NormalizePort(_capturedPort), NormalizePort(currentPort), StringComparison.OrdinalIgnoreCase))
            {
                InvalidateSession();
                throw new InvalidOperationException(
                    $"DesktopSessionGuard: Port changed from '{_capturedPort}' to '{currentPort}'. Session invalidated.");
            }

            // Validate database name
            if (_capturedDatabaseName != currentDatabaseName)
            {
                InvalidateSession();
                throw new InvalidOperationException(
                    $"DesktopSessionGuard: Database changed from '{_capturedDatabaseName}' to '{currentDatabaseName}'. Model was reloaded. Session invalidated.");
            }

            // Validate compatibility level
            if (_capturedCompatibilityLevel != currentCompatibilityLevel)
            {
                InvalidateSession();
                throw new InvalidOperationException(
                    $"DesktopSessionGuard: CompatibilityLevel changed from '{_capturedCompatibilityLevel}' to '{currentCompatibilityLevel}'. Model was reloaded. Session invalidated.");
            }
        }
        catch (InvalidOperationException)
        {
            throw; // Re-throw our validation exceptions
        }
        catch (Exception ex)
        {
            if (_logger != null)
            {
                _ = _logger.LogErrorAsync($"DesktopSessionGuard: Error validating session: {ex.Message}", ex);
            }
            InvalidateSession();
            throw new InvalidOperationException(
                "DesktopSessionGuard: Failed to validate session. Session invalidated.", ex);
        }
    }

    /// <summary>
    /// Normalizes a connection string for comparison. A bare port ("54787") and a full server string
    /// ("localhost:54787") address the same Desktop instance and must not read as a session change.
    /// </summary>
    internal static string NormalizePort(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return string.Empty;

        var value = connectionString.Trim();
        return value.Contains(':') ? value : $"localhost:{value}";
    }

    /// <summary>
    /// Invalidates the current session (call when session changes)
    /// </summary>
    public void InvalidateSession()
    {
        _sessionInitialized = false;
        _capturedPort = null;
        _capturedDatabaseName = null;
        _capturedCompatibilityLevel = null;

        if (_logger != null)
        {
            _ = _logger.LogWarningAsync("DesktopSessionGuard: Session invalidated");
        }
    }

    /// <summary>
    /// Gets the current session info (for debugging/logging)
    /// </summary>
    public SessionInfo? GetSessionInfo()
    {
        if (!_sessionInitialized)
            return null;

        return new SessionInfo
        {
            Port = _capturedPort,
            DatabaseName = _capturedDatabaseName,
            CompatibilityLevel = _capturedCompatibilityLevel
        };
    }

    public class SessionInfo
    {
        public string? Port { get; set; }
        public string? DatabaseName { get; set; }
        public int? CompatibilityLevel { get; set; }
    }
}

