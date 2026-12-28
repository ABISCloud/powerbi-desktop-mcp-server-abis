using System.Text.Json;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Capabilities.V2;

public sealed class PbiConnect : IMcpCapability
{
    private readonly TomConnectionManager _connectionManager;
    private readonly PortDiscoveryService _portDiscovery;
    private readonly IModelOperations _modelOperations;
    private readonly FileLogger? _logger;
    private bool _blockWrites;

    public PbiConnect(
        TomConnectionManager connectionManager,
        PortDiscoveryService portDiscovery,
        IModelOperations modelOperations,
        FileLogger? logger = null)
    {
        _connectionManager = connectionManager;
        _portDiscovery = portDiscovery;
        _modelOperations = modelOperations;
        _logger = logger;
    }

    public string Name => "pbi.connect";

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var started = DateTime.UtcNow;

        string? explicitPort = null;
        string? modelNameFilter = null;
        if (parameters.HasValue && parameters.Value.ValueKind == JsonValueKind.Object)
        {
            if (parameters.Value.TryGetProperty("port", out var portProp))
            {
                // Agents send the port as a string or as a number; a number used to be ignored silently.
                explicitPort = portProp.ValueKind switch
                {
                    JsonValueKind.String => portProp.GetString(),
                    JsonValueKind.Number => portProp.GetRawText(),
                    _ => null
                };
            }

            if (parameters.Value.TryGetProperty("modelName", out var modelNameProp) && modelNameProp.ValueKind == JsonValueKind.String)
            {
                modelNameFilter = modelNameProp.GetString();
            }
        }

        if (!string.IsNullOrWhiteSpace(explicitPort) && !LocalEndpoint.TryNormalize(explicitPort, out _))
        {
            return ErrorResult(
                "InvalidPort",
                $"'{explicitPort}' is not a Power BI Desktop endpoint on this machine. pbi_connect does not connect to remote servers.",
                LocalEndpoint.Guidance);
        }

        var server = ResolveServer(explicitPort);
        if (string.IsNullOrWhiteSpace(server))
        {
            return ErrorResult("ConnectionNotFound", "No active Power BI Desktop model was discovered.", "Open Power BI Desktop with a PBIX model and retry pbi_connect.");
        }

        _connectionManager.ConnectionString = server;
        if (!_connectionManager.TestConnection())
        {
            return ErrorResult("ConnectionFailed", $"Failed to connect to '{server}'.", "Ensure the target Power BI Desktop model is still open and retry pbi_connect.");
        }

        _modelOperations.EnsureConnected();
        var model = _modelOperations.GetModel();
        var database = model.Database ?? _connectionManager.GetServer().Databases.Cast<Database>().FirstOrDefault();
        if (database == null)
        {
            return ErrorResult("DatabaseNotFound", "No connected tabular database is available.", "Open a PBIX model and retry pbi_connect.");
        }

        if (!string.IsNullOrWhiteSpace(modelNameFilter) &&
            !database.Name.Contains(modelNameFilter, StringComparison.OrdinalIgnoreCase))
        {
            return ErrorResult(
                "ModelFilterMismatch",
                $"Connected model '{database.Name}' does not match requested filter '{modelNameFilter}'.",
                "Specify a matching modelName filter or omit modelName.");
        }

        var compatibilityLevel = database.CompatibilityLevel;
        var compatibilityWarning = compatibilityLevel < 1567
            ? $"Compatibility level {compatibilityLevel} is below recommended 1567; basic writes (tables, measures, relationships) are supported."
            : null;
        _blockWrites = false; // the sidecar never hard-blocks writes; compatibility is advisory only

        var culture = model.Culture ?? string.Empty;
        var localeWarning = GetLocaleWarning(culture);

        var tableInfos = model.Tables.Cast<Table>().Select(table => new
        {
            name = table.Name,
            userColumnCount = table.Columns.Cast<Column>().Count(c => !c.Name.StartsWith("RowNumber", StringComparison.OrdinalIgnoreCase)),
            measureCount = table.Measures.Count
        }).ToList();

        var pendingTables = tableInfos
            .Where(t => t.userColumnCount == 0)
            .Select(t => t.name)
            .ToList();

        var schemaState = pendingTables.Count > 0 ? "pending_tables_present" : "all_materialized";
        var nextStep = localeWarning != null
            ? "Set a valid model locale/culture in Power BI Desktop (File → Options → Regional Settings) and reconnect. Locale 4096 will cause data refresh to fail."
            : pendingTables.Count > 0
                ? "Open Power Query and run Close & Apply to materialize pending table schemas."
                : compatibilityWarning != null
                    ? "Basic writes are available. For full feature support consider upgrading the compatibility level in Power BI Desktop."
                    : null;

        var sidecarPort = TryGetIntEnvironment("MCP_HTTP_PORT");
        var sidecarUrl = sidecarPort.HasValue ? $"http://127.0.0.1:{sidecarPort.Value}" : "stdio://localhost";
        var elapsedMs = (int)Math.Max(0, (DateTime.UtcNow - started).TotalMilliseconds);

        if (_logger != null)
        {
            await _logger.LogInfoAsync($"pbi_connect connected to {server} ({database.Name})", cancellationToken);
        }

        return new
        {
            success = true,
            port = server.Split(':').Last(),
            modelName = database.Name,
            databaseId = database.ID,
            connectedAt = DateTime.UtcNow.ToString("O"),
            workspacePath = ResolveWorkspacePath(server),
            compatibilityLevel = compatibilityLevel,
            compatibilityWarning,
            locale = culture,
            localeWarning,
            tableCount = tableInfos.Count,
            measureCount = tableInfos.Sum(t => t.measureCount),
            relationshipCount = model.Relationships.Count,
            schemaState,
            pendingTables,
            sidecar = new
            {
                port = sidecarPort ?? 0,
                url = sidecarUrl,
                healthy = true
            },
            timing = new { totalMs = elapsedMs },
            nextStep,
            blockWrites = _blockWrites
        };
    }

    private string? ResolveServer(string? explicitPort)
    {
        if (!string.IsNullOrWhiteSpace(explicitPort))
        {
            return LocalEndpoint.TryNormalize(explicitPort, out var local) ? local : null;
        }

        return _portDiscovery.DiscoverPort();
    }

    private string ResolveWorkspacePath(string server)
    {
        var allPorts = _portDiscovery.GetAllPortInfo();
        var match = allPorts.FirstOrDefault(p => string.Equals(p.Server, server, StringComparison.OrdinalIgnoreCase));
        return match?.WorkspacePath ?? string.Empty;
    }

    private static string? GetLocaleWarning(string culture)
    {
        if (string.IsNullOrWhiteSpace(culture))
        {
            return "Model culture is empty.";
        }

        if (int.TryParse(culture, out var lcid))
        {
            if (lcid is 0 or 4096)
            {
                return $"Locale LCID '{lcid}' is invalid.";
            }

            if ((lcid & unchecked((int)0xFFFF0000)) != 0)
            {
                return $"Locale LCID '{lcid}' contains unsupported flag bits.";
            }
        }

        return null;
    }

    private static int? TryGetIntEnvironment(string key)
    {
        var raw = Environment.GetEnvironmentVariable(key);
        if (int.TryParse(raw, out var value))
        {
            return value;
        }

        return null;
    }

    private static object ErrorResult(string code, string message, string nextStep)
        => new
        {
            success = false,
            error = new
            {
                code,
                message,
                nextStep
            }
        };
}
