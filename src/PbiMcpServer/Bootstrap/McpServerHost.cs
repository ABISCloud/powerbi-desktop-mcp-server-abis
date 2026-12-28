using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Net.Http.Json;
using PbiMcpServer.Capabilities.Prerequisites;
using PbiMcpServer.Capabilities;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.ErrorHandling;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Infrastructure.Robustness;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Context;
using PbiMcpServer.Services.Documentation;
using PbiMcpServer.Services.Metadata;
using PbiMcpServer.Services.Resources;
using PbiMcpServer.Services.AI;
using PbiMcpServer.Services.Telemetry;

namespace PbiMcpServer.Bootstrap;

/// <summary>
/// MCP JSON-RPC server host supporting stdio transport
/// </summary>
public class McpServerHost : IMcpSamplingClient
{
    private const bool UseNewPrerequisiteLifecycle = false;
    
    // JSON Serialization Options
    // With trimming disabled (PublishTrimmed=false), new JsonSerializerOptions instances have reflection enabled by default
    // We can create properly configured instances for MCP protocol compliance
    
    // Default options for general serialization
    private static readonly JsonSerializerOptions DefaultJsonOptions = new JsonSerializerOptions();
    
    // Request deserialization options - case-insensitive for MCP protocol compatibility
    private static readonly JsonSerializerOptions RequestDeserializeOptions = new JsonSerializerOptions
    {
        PropertyNameCaseInsensitive = true
    };
    
    // Response serialization options - camelCase for MCP protocol compliance, ignore null Error fields.
    // UnsafeRelaxedJsonEscaping preserves non-ASCII characters (em-dash, smart quotes, accented letters, etc.)
    // as their literal UTF-8 form rather than escaping them as \uXXXX sequences. Combined with
    // Console.OutputEncoding = UTF8 in Program.cs this prevents double-encoding on Windows.
    private static readonly JsonSerializerOptions ResponseSerializeOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
    
    // Notification serialization options - camelCase for MCP protocol compliance
    private static readonly JsonSerializerOptions NotificationSerializeOptions = new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
    
    // Indented serialization options for logging/debugging
    private static readonly JsonSerializerOptions IndentedSerializeOptions = new JsonSerializerOptions
    {
        WriteIndented = true
    };
    
    private readonly Dictionary<string, IMcpCapability> _capabilities = new();
    private readonly TextReader _input;
    private readonly TextWriter _output;
    private readonly FileLogger? _logger;
    private readonly TomConnectionManager? _connectionManager;
    private readonly PortDiscoveryService? _portDiscovery;
    private readonly IPrerequisiteLogger? _prerequisiteLogger;
    private readonly ToolMetadataService _toolMetadata;
    private readonly ResourceContentProvider _resourceProvider;
    private readonly PbiAgentConfigService _agentConfigService;
    private readonly CurrentWorkspaceService? _currentWorkspaceService;
    private readonly DeprecatedToolTelemetryService _deprecatedToolTelemetry = new();
    private bool _running = false;
    private readonly Dictionary<string, TaskCompletionSource<JsonElement>> _pendingResponses = new();
    private readonly object _writeLock = new();
    
    // Concurrent request processing semaphores
    private readonly SemaphoreSlim _requestSemaphore = new(4, 4); // Max 4 concurrent requests
    private readonly SemaphoreSlim _tomSemaphore = new(1, 1); // TOM operations are not thread-safe - serialize them

    /// <summary>
    /// Replaces every per-tool timeout. Only tests set this: the real timeouts are 30 seconds and more,
    /// too long to exercise the timeout and lock hand-over paths in a unit test.
    /// </summary>
    internal TimeSpan? ToolTimeoutOverride { get; set; }
    private static readonly HttpClient TraceHttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(2)
    };

    private const string SidecarServerName = "pbidesktop-tom-sidecar";

    /// <summary>What the server calls itself in the initialize answer. Clients show this to the user.</summary>
    internal const string ServerName = "powerbi-desktop-mcp-server-abis";
    internal const string ServerTitle = "Power BI Desktop MCP Server";

    /// <summary>
    /// Major.Minor.Patch of this assembly (the Version in PbiMcpServer.csproj), so the number a client
    /// shows cannot drift from the build.
    /// </summary>
    internal static readonly string ServerVersion = ReadServerVersion();

    private static string ReadServerVersion()
    {
        var version = typeof(McpServerHost).Assembly.GetName().Version;
        return version == null ? "0.0.0" : $"{version.Major}.{version.Minor}.{version.Build}";
    }
    private const string TraceEndpoint = "/mcp/trace";
    private const string BillingCurrency = "EUR";
    private const string BillingUnit = "per_call";
    private const int BillingConfigVersion = 1;
    private const decimal DefaultBillingRatePerCall = 0.05m;
    private const int DefaultExpectedDurationMs = 100;
    private static readonly HashSet<string> DeprecatedToolNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "connect_model",
        "test_connection",
        "model_info",
        "list_tables",
        "list_columns",
        "list_relationships",
        "list_measures",
        "run_dmv",
        "get_powerquery_expression",
        "partition_get",
        "model_health",
        "smart_table_create",
        "table_update",
        "update_powerquery_expression",
        "table_delete",
        "delete_powerquery_table",
        "table_refresh",
        "partition_refresh",
        "measure_create",
        "measure_update",
        "batch_write",
        "relationship_create"
    };

    public McpServerHost(
        TextReader input, 
        TextWriter output, 
        FileLogger? logger = null, 
        TomConnectionManager? connectionManager = null, 
        PortDiscoveryService? portDiscovery = null,
        IPrerequisiteLogger? prerequisiteLogger = null,
        PbiAgentConfigService? agentConfigService = null,
        CurrentWorkspaceService? currentWorkspaceService = null)
    {
        _input = input;
        _output = output;
        _logger = logger;
        _connectionManager = connectionManager;
        _portDiscovery = portDiscovery;
        _prerequisiteLogger = prerequisiteLogger ?? (logger != null ? new PrerequisiteLogger(logger) : null);
        _toolMetadata = new ToolMetadataService();
        _resourceProvider = new ResourceContentProvider(_capabilities);
        _agentConfigService = agentConfigService ?? new PbiAgentConfigService(logger);
        _currentWorkspaceService = currentWorkspaceService;
    }

    /// <summary>
    /// Sends a sampling/createMessage request to the MCP client (Claude Desktop) and awaits a response.
    /// Sequential operation - waits for Claude to complete analysis without artificial timeout.
    /// </summary>
    /// <param name="systemPrompt">System prompt for the AI</param>
    /// <param name="userPrompt">User prompt for the AI</param>
    /// <param name="maxTokens">Maximum tokens for the response</param>
    /// <param name="timeoutSeconds">Timeout in seconds (default 15 = quick fallback to rule-based analysis)</param>
    /// <param name="cancellationToken">Cancellation token</param>
    public async Task<JsonElement> SendSamplingRequestAsync(
        string systemPrompt, 
        string userPrompt, 
        int maxTokens = 4096, 
        int timeoutSeconds = 15, 
        CancellationToken cancellationToken = default)
    {
        var requestId = Guid.NewGuid().ToString();
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_pendingResponses)
        {
            _pendingResponses[requestId] = tcs;
        }

        var request = new
        {
            jsonrpc = "2.0",
            id = requestId,
            method = "sampling/createMessage",
            @params = new
            {
                messages = new[]
                {
                    new { role = "system", content = new[] { new { type = "text", text = systemPrompt } } },
                    new { role = "user", content = new[] { new { type = "text", text = userPrompt } } }
                },
                maxTokens
            }
        };

        // CRITICAL: Use ResponseSerializeOptions (WriteIndented=false) for JSON-RPC over stdio
        // JSON-RPC uses newline-delimited JSON - each message MUST be a single line
        // Using IndentedSerializeOptions here caused Claude Desktop to parse each line separately,
        // resulting in "Unexpected token ']'" and "Unexpected token '}'" parse errors
        var payload = JsonSerializer.Serialize(request, ResponseSerializeOptions);

        lock (_writeLock)
        {
            _output.WriteLine(payload);
            _output.Flush();
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        await using (cts.Token.Register(() =>
        {
            lock (_pendingResponses)
            {
                if (_pendingResponses.Remove(requestId))
                {
                    tcs.TrySetResult(JsonDocument.Parse("{\"error\":\"sampling timeout\"}").RootElement.Clone());
                }
            }
        }))
        {
            return await tcs.Task.ConfigureAwait(false);
        }
    }

    private async Task<string> GetAutodocResourceAsync(string uri, CancellationToken cancellationToken)
    {
        if (!SectionCache.HasDocument)
            throw new InvalidOperationException("No autodoc content is available. Run model.autoDocument to generate documentation first.");

        var (paths, manifests, generatedAt) = SectionCache.Get();
        var extractor = new SectionExtractor();

        if (uri.Equals("autodoc://manifest", StringComparison.OrdinalIgnoreCase))
        {
            return JsonSerializer.Serialize(new { generatedAt, manifests }, IndentedSerializeOptions);
        }

        if (uri.Equals("autodoc://latest", StringComparison.OrdinalIgnoreCase))
        {
            var path = paths.TryGetValue("main", out var mainPath) ? mainPath : paths.Values.First();
            return await File.ReadAllTextAsync(path, cancellationToken);
        }

        if (uri.StartsWith("autodoc://document/", StringComparison.OrdinalIgnoreCase))
        {
            var docId = uri["autodoc://document/".Length..];
            var path = SectionCache.GetPath(docId);
            return await File.ReadAllTextAsync(path, cancellationToken);
        }

        if (uri.StartsWith("autodoc://section/", StringComparison.OrdinalIgnoreCase))
        {
            var remainder = uri["autodoc://section/".Length..];
            var parts = remainder.Split('/', StringSplitOptions.RemoveEmptyEntries);

            string docId;
            string sectionId;

            if (parts.Length == 2)
            {
                docId = parts[0];
                sectionId = parts[1];
            }
            else if (parts.Length == 1)
            {
                docId = "main";
                sectionId = parts[0];
            }
            else
            {
                throw new InvalidOperationException("Invalid autodoc section URI format. Use autodoc://section/{sectionId} or autodoc://section/{documentId}/{sectionId}.");
            }

            var path = SectionCache.GetPath(docId);
            var manifest = manifests.FirstOrDefault(m => string.Equals(m.DocumentId, docId, StringComparison.OrdinalIgnoreCase))
                           ?? manifests.First();

            return extractor.GetSectionContentFromFile(path, sectionId, manifest.DocumentId);
        }

        throw new InvalidOperationException($"Unsupported autodoc URI: {uri}");
    }

    /// <summary>
    /// Registers a capability handler
    /// </summary>
    public void RegisterCapability(IMcpCapability capability)
    {
        _capabilities[capability.Name] = capability;
    }

    /// <summary>
    /// Starts the MCP server and begins processing requests
    /// </summary>
    public async Task RunAsync(CancellationToken cancellationToken = default)
    {
        _running = true;
        if (_logger != null)
            await _logger.LogInfoAsync("Starting request loop - reading from stdin...");

        while (_running && !cancellationToken.IsCancellationRequested)
        {
            try
            {
                var line = await _input.ReadLineAsync();
                if (line == null)
                {
                    if (_logger != null)
                        await _logger.LogInfoAsync("Received null line - stdin closed, shutting down");
                    break;
                }

                if (string.IsNullOrWhiteSpace(line))
                {
                    if (_logger != null)
                        await _logger.LogDebugAsync("Received empty line, skipping");
                    continue;
                }

                // Trim the line to remove any trailing whitespace/newlines
                line = line.Trim();
                
                if (_logger != null)
                    await _logger.LogDebugAsync($"Received line from stdin ({line.Length} chars)");

                // Fire-and-forget request processing with bounded concurrency
                _ = ProcessRequestWithSemaphoreAsync(line, cancellationToken);
            }
            catch (Exception ex)
            {
                if (_logger != null)
                    await _logger.LogErrorAsync($"Error in request loop: {ex.Message}", ex);
                await SendErrorResponseAsync(null, -32000, $"Internal error: {ex.Message}", ex);
            }
        }
        
        if (_logger != null)
            await _logger.LogInfoAsync("Request loop ended - server stopping");
    }

    /// <summary>
    /// Wraps request processing with semaphore for bounded concurrency
    /// </summary>
    private async Task ProcessRequestWithSemaphoreAsync(string jsonLine, CancellationToken cancellationToken)
    {
        await _requestSemaphore.WaitAsync(cancellationToken);
        try
        {
            await ProcessRequestAsync(jsonLine, cancellationToken);
        }
        catch (Exception ex)
        {
            // Exceptions in fire-and-forget processing should be logged but not crash the loop
            if (_logger != null)
                await _logger.LogErrorAsync($"Error processing request: {ex.Message}", ex);
            
            // Try to send error response
            try
            {
                await SendErrorResponseAsync(null, -32000, $"Request processing error: {ex.Message}", ex);
            }
            catch
            {
                // If error response fails, just log it
            }
        }
        finally
        {
            _requestSemaphore.Release();
        }
    }
    
    /// <summary>
    /// Processes a single JSON-RPC request
    /// </summary>
    private async Task ProcessRequestAsync(string jsonLine, CancellationToken cancellationToken)
    {
        try
        {
            using var doc = JsonDocument.Parse(jsonLine);
            var root = doc.RootElement;

            // Response path: has id and (result or error) but no method
            if (root.TryGetProperty("id", out var respId) && !root.TryGetProperty("method", out _))
            {
                var idString = respId.ToString();
                TaskCompletionSource<JsonElement>? pending = null;
                lock (_pendingResponses)
                {
                    _pendingResponses.TryGetValue(idString, out pending);
                    if (pending != null)
                        _pendingResponses.Remove(idString);
                }

                if (pending != null)
                {
                    if (root.TryGetProperty("error", out var errorEl))
                    {
                        var msg = errorEl.TryGetProperty("message", out var msgEl) ? msgEl.GetString() : "sampling error";
                        var errorCode = errorEl.TryGetProperty("code", out var codeEl) && codeEl.TryGetInt32(out var codeVal) ? codeVal : (int?)null;
                        // -32601 ("Method not found") for a sampling/createMessage request specifically
                        // means the connected MCP client does not implement server-initiated sampling at
                        // all (not that anything is misconfigured on this server) -- give a clear,
                        // actionable message instead of the bare client-reported string, which otherwise
                        // reads like a generic/unrelated failure (see MCP_LIVE_MODEL_AUDIT.md, finding L3).
                        var exceptionMessage = errorCode == -32601
                            ? "The connected MCP client does not support server-initiated sampling requests " +
                              "(sampling/createMessage), which this capability requires to draft content. This is a " +
                              "client capability gap, not a server misconfiguration -- it will fail the same way on " +
                              $"every call until the client adds sampling support. (Client-reported error: \"{msg}\")"
                            : msg ?? "sampling error";
                        pending.TrySetException(new InvalidOperationException(exceptionMessage));
                    }
                    else if (root.TryGetProperty("result", out var resultEl))
                    {
                        pending.TrySetResult(resultEl.Clone());
                    }
                    else
                    {
                        pending.TrySetException(new InvalidOperationException("sampling response missing result"));
                    }
                    return;
                }
            }

            var request = JsonSerializer.Deserialize<McpRequest>(jsonLine, RequestDeserializeOptions);
            if (request == null)
            {
                if (_logger != null)
                    await _logger.LogErrorAsync("Parse error: request is null", null, cancellationToken);
                await SendErrorResponseAsync(null, -32700, "Parse error: request is null", null);
                return;
            }

            // Log request
            if (_logger != null)
                await _logger.LogRequestAsync(request.Method ?? "unknown", request.Params, cancellationToken);

            // Handle notifications (no response)
            if (request.Id == null)
            {
                await HandleNotificationAsync(request, cancellationToken);
                return;
            }

            // Handle requests (with response)
            var response = await HandleRequestAsync(request, cancellationToken);
            
            // Log response
            if (_logger != null)
                await _logger.LogResponseAsync(
                    request.Method ?? "unknown", 
                    response.Result, 
                    response.Error != null, 
                    response.Error,
                    cancellationToken);
            
            await SendResponseAsync(response, ResolveResponseToolName(request));
        }
        catch (JsonException ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync("JSON parse error", ex, cancellationToken);
            await SendErrorResponseAsync(null, -32700, "Parse error", ex);
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"Internal error: {ex.Message}", ex, cancellationToken);
            await SendErrorResponseAsync(null, -32000, $"Internal error: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Handles a JSON-RPC request from HTTP transport.
    /// Public entry point for HttpMcpServer to dispatch requests to registered capabilities.
    /// </summary>
    /// <param name="request">The MCP JSON-RPC request</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>The MCP JSON-RPC response</returns>
    public async Task<McpResponse> HandleHttpRequestAsync(McpRequest request, CancellationToken cancellationToken)
    {
        if (_logger != null)
            await _logger.LogInfoAsync($"[HTTP] Processing request: {request.Method}");
        
        return await HandleRequestAsync(request, cancellationToken);
    }

    /// <summary>
    /// Handles a JSON-RPC request
    /// </summary>
    private async Task<McpResponse> HandleRequestAsync(McpRequest request, CancellationToken cancellationToken)
    {
        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = request.Id
        };

        try
        {
            // Handle standard MCP protocol methods
            if (request.Method == "initialize")
            {
                var initResponse = await HandleInitializeAsync(request);
                // Note: Server-sent notifications/initialized is optional per MCP protocol.
                // The client will send it after receiving the initialize response.
                // Sending it here causes validation errors, so we let the client handle it.
                if (_logger != null)
                    await _logger.LogInfoAsync("✅ Initialize handshake complete - Claude Desktop connected!");
                return initResponse;
            }
            else if (request.Method == "tools/list")
            {
                if (_logger != null)
                    await _logger.LogInfoAsync("RECEIVED: tools/list request - Claude Desktop is discovering available tools");
                var toolsListResponse = await HandleToolsListAsync(request);
                if (_logger != null)
                    await _logger.LogInfoAsync($"SENDING: tools/list response - {_capabilities.Count} tools available");
                return toolsListResponse;
            }
            else if (request.Method == "tools/call")
            {
                DebugNdjsonLogger.Log(
                    runId: "pre-fix",
                    hypothesisId: "H0",
                    location: "McpServerHost.ProcessRequestAsync:tools/call",
                    message: "Routing to HandleToolsCallAsync",
                    data: new { requestId = request.Id, method = request.Method, hasParams = request.Params != null });
                return await HandleToolsCallAsync(request, cancellationToken);
            }
            else if (request.Method == "resources/list")
            {
                return await HandleResourcesListAsync(request);
            }
            else if (request.Method == "resources/read")
            {
                return await HandleResourcesReadAsync(request, cancellationToken);
            }
            else if (request.Method == "ping")
            {
                // MCP spec: either side may ping; the receiver must reply promptly with an empty result.
                response.Result = new { };
            }
            else if (request.Method == "logging/setLevel")
            {
                // initialize advertises the logging capability, so clients such as VS Code call this
                // right after connecting. Without a handler it fell through to -32601 and VS Code logged
                // "Failed to set MCP server log level". The file logger has a fixed level, so the
                // request is acknowledged but does not change what gets logged.
                if (_logger != null)
                    await _logger.LogInfoAsync("RECEIVED: logging/setLevel - acknowledged (file log level is fixed)");
                response.Result = new { };
            }
            // Handle custom capabilities
            else if (_capabilities.TryGetValue(request.Method, out var capability))
            {
                JsonElement? parameters = null;
                if (request.Params != null)
                {
                    var paramsJson = JsonSerializer.Serialize(request.Params, DefaultJsonOptions);
                    parameters = JsonSerializer.Deserialize<JsonElement>(paramsJson, DefaultJsonOptions);
                }

                // Same rule as tools/call: model-bound capabilities run one at a time, and a call does
                // not wait for the lock longer than the tool's timeout. Without the limit, calls made
                // while a model operation hangs would queue up forever and never answer.
                var usesTom = UsesTom(capability);
                if (usesTom)
                {
                    var lockTimeout = GetToolTimeout(capability.Name);
                    if (!await _tomSemaphore.WaitAsync(lockTimeout, cancellationToken))
                    {
                        throw new TimeoutException(
                            $"'{request.Method}' could not start within {lockTimeout.TotalSeconds}s because a previous model operation " +
                            "is still running. The Analysis Services session may be unresponsive — wait for the operation to " +
                            "finish or reconnect with 'pbi_connect'.");
                    }
                }
                try
                {
                    response.Result = await capability.HandleAsync(parameters, cancellationToken);
                }
                finally
                {
                    if (usesTom)
                        _tomSemaphore.Release();
                }
            }
            else
            {
                response.Result = null;
                response.Error = new McpError
                {
                    Code = -32601,
                    Message = $"Method not found: {request.Method}"
                };
            }
        }
        catch (Exception ex)
        {
            response.Result = null;
            response.Error = new McpError
            {
                Code = -32000,
                Message = ex.Message,
                Data = ex.ToString()
            };
        }

        return response;
    }

    /// <summary>
    /// Handles the initialize request (MCP protocol handshake)
    /// </summary>
    /// <summary>
    /// Checks if a capability requires an active connection
    /// </summary>
    private bool RequiresConnection(IMcpCapability capability)
    {
        // File-only and bridge-only capabilities never need a model.
        if (capability is IModelIndependentCapability)
            return false;

        var capabilityName = capability.Name;

        // Connection-related capabilities and metadata-only capabilities don't require a connection.
        // pbi.connect must be here: it is the tool the connection error tells the user to run, so it
        // has to work when nothing is connected and auto-discovery has failed.
        var connectionCapabilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "pbi.connect",
            "model.listPorts",
            "model.connect",
            "model.testConnection",
            "model.info",
            "model.listCapabilities"
        };

        // ABIS-only capabilities that only need ABIS bridge (not Power BI Desktop)
        var abisOnlyCapabilities = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "abis.getCurrentWorkspace",
            "abis.listWorkspaces",
            "abis.listGraphs",
            "abis.listFiles",
            "abis.readFile",
            "abis.inspectExcelFile",
            "abis.readRules",
            "abis.readClassifiers",
            "abis.writeClassifier",
            "abis.deleteClassifier",
            "abis.query",
            "abis.queryAutodocJson",
            "abis.queryMetafiles",
            "model.readSops",
            "abis.systemHealth",
            "abis.agentDiscover",
            "abis.core.slice.get",
            "abis.core.slice.list",
            "abis.core.rules.create",
            "abis.core.rules.read",
            "abis.core.rules.update",
            "abis.core.rules.delete",
            "model.gxpDocument"  // GxP documentation only needs ABIS workspace data
        };

        return !connectionCapabilities.Contains(capabilityName) && 
               !abisOnlyCapabilities.Contains(capabilityName);
    }
    
    /// <summary>
    /// Gets the timeout for a given tool/capability
    /// </summary>
    private TimeSpan GetToolTimeout(string capabilityName)
    {
        if (ToolTimeoutOverride is { } overridden)
            return overridden;

        if (string.Equals(capabilityName, "model.enrichAbisGraph", StringComparison.OrdinalIgnoreCase))
            return TimeSpan.FromSeconds(300);

        // Autodoc tools - 120 seconds
        if (capabilityName.Contains("autoDocument", StringComparison.OrdinalIgnoreCase) ||
            capabilityName.Contains("gxpDocument", StringComparison.OrdinalIgnoreCase))
        {
            return TimeSpan.FromSeconds(120);
        }
        
        // DAX/DMV query tools - 60 seconds
        if (capabilityName.Contains("dax", StringComparison.OrdinalIgnoreCase) ||
            capabilityName.Contains("dmv", StringComparison.OrdinalIgnoreCase) ||
            capabilityName.Contains("query", StringComparison.OrdinalIgnoreCase))
        {
            return TimeSpan.FromSeconds(60);
        }
        
        // Default for metadata and write operations - 30 seconds
        return TimeSpan.FromSeconds(30);
    }
    
    /// <summary>
    /// Checks if a capability uses TOM and needs serialization.
    ///
    /// The lock is the default. TOM is not thread-safe, and the host runs several requests at once,
    /// so a capability has to opt out explicitly (<see cref="IModelIndependentCapability"/>). This used
    /// to be decided by a "model." name prefix, which left pbi.read and the pbi.write* tools unlocked.
    /// </summary>
    private static bool UsesTom(IMcpCapability capability)
    {
        if (capability is IModelIndependentCapability)
            return false;

        // ABIS-only capabilities don't use TOM
        return !capability.Name.StartsWith("abis.", StringComparison.OrdinalIgnoreCase);
    }

    private async Task<McpResponse> HandleInitializeAsync(McpRequest request)
    {
        if (_logger != null)
        {
            _ = _logger.LogInfoAsync("RECEIVED: initialize request from Claude Desktop");
        }
        
        // Dynamically build tools object from registered capabilities
        var toolsDict = new Dictionary<string, object>();
        foreach (var capability in _capabilities.Values)
        {
            var toolName = _toolMetadata.GetToolNameFromCapabilityName(capability.Name);
            if (!string.IsNullOrEmpty(toolName))
            {
                toolsDict[toolName] = new { };
            }
        }
        
        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = request.Id,
            Result = new
            {
                protocolVersion = "2025-06-18",
                capabilities = new
                {
                    resources = new
                    {
                        model_schema = new { },
                        dax_examples = new { },
                        measure_catalog = new { },
                        relationship_schema = new { },
                        relationship_best_practices = new { },
                        powerquery_examples = new { },
                        report_schema = new { },
                        visual_schema = new { },
                        visual_examples = new { },
                        report_design_schema = new { }
                    },
                    tools = toolsDict,
                    logging = new
                    {
                        supportsLogLevels = true
                    }
                },
                serverInfo = new
                {
                    name = ServerName,
                    title = ServerTitle,
                    version = ServerVersion,
                    vendor = "ABIS",
                    agentType = "abis-analyst-architect", // ABIS naming convention: abis-{style}
                    manifestVersion = "1.0.0",
                    description = "Reads, queries, checks and changes the model that is open in Power BI Desktop. Works on its own. ABIS Desktop adds a knowledge graph, data lineage and audit trails on top."
                }
            }
        };

        if (_logger != null)
        {
            await _logger.LogInfoAsync("SENDING: initialize response");
            await _logger.LogInfoAsync("  Protocol Version: 2025-06-18");
            await _logger.LogInfoAsync($"  Server Name: {ServerName}");
            await _logger.LogInfoAsync($"  Server Version: {ServerVersion}");
            await _logger.LogInfoAsync("  Agent Type: abis-analyst-architect (ABIS Analyst & Architect Agent)");
            await _logger.LogInfoAsync($"  Capabilities: tools ({toolsDict.Count}), resources (10), logging");
        }

        // Note: initialized notification will be sent after the response is sent
        // This is handled in HandleRequestAsync after the response is returned

        return response;
    }

    /// <summary>
    /// Handles tools/list request - exposes capabilities as tools
    /// </summary>
    private async Task<McpResponse> HandleToolsListAsync(McpRequest request)
    {
        var tools = new List<object>();

        foreach (var capability in _capabilities.Values)
        {
            var userFacingName = _toolMetadata.GetToolNameFromCapabilityName(capability.Name);
            if (userFacingName != null && DeprecatedToolNames.Contains(userFacingName))
                continue;

            var tool = _toolMetadata.GetToolDefinition(capability.Name);
            if (tool != null)
            {
                tools.Add(tool);
                if (_logger != null)
                    await _logger.LogInfoAsync($"  - Registered tool: {capability.Name}");
            }
        }

        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = request.Id,
            Result = new { tools }
        };

        if (_logger != null)
            await _logger.LogInfoAsync($"Returning {tools.Count} tools to Claude Desktop");

        return response;
    }

    /// <summary>
    /// Gets tool definition for a capability
    /// </summary>
    private object? GetToolDefinition(string capabilityName) => _toolMetadata.GetToolDefinition(capabilityName);


    /// <summary>
    /// Handles tools/call request - routes to appropriate capability
    /// </summary>
    private async Task<McpResponse> HandleToolsCallAsync(McpRequest request, CancellationToken cancellationToken)
    {
        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = request.Id
        };

        // Declare variables outside try block for access in catch block
        string? toolName = null;
        string? methodName = null;
        JsonElement? arguments = null;
        var toolStartTimeUtc = DateTime.UtcNow;

        try
        {
            DebugNdjsonLogger.Log(
                runId: "pre-fix",
                hypothesisId: "H0",
                location: "McpServerHost.HandleToolsCallAsync:entry",
                message: "HandleToolsCallAsync entry point",
                data: new { requestId = request.Id, hasParams = request.Params != null, method = request.Method });
            
            if (request.Params == null)
            {
                if (_logger != null)
                {
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                    await _logger.LogErrorAsync("INVALID REQUEST ERROR", null, cancellationToken);
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                    await _logger.LogErrorAsync("Error: Invalid params - missing tool name", null, cancellationToken);
                    await _logger.LogErrorAsync("Request params: null", null, cancellationToken);
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                }
                response.Result = null;
                response.Error = new McpError
                {
                    Code = -32602,
                    Message = "Invalid params: missing tool name",
                    Data = new
                    {
                        errorType = "InvalidRequest",
                        message = "The request is missing required 'params' object",
                        suggestion = "Ensure the request includes a 'params' object with a 'name' property specifying the tool to call"
                    }
                };
                return response;
            }

            // Parse params to get tool name
            // Avoid double serialization - request.Params is already a JsonElement when deserialized
            JsonElement paramsElement;
            if (request.Params is JsonElement je)
            {
                paramsElement = je;
            }
            else
            {
                // Fallback for non-JsonElement types (shouldn't happen with standard deserialization)
                var paramsJson = JsonSerializer.Serialize(request.Params, DefaultJsonOptions);
                paramsElement = JsonSerializer.Deserialize<JsonElement>(paramsJson, DefaultJsonOptions);
            }

            if (!paramsElement.TryGetProperty("name", out var nameElement))
            {
                if (_logger != null)
                {
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                    await _logger.LogErrorAsync("INVALID REQUEST ERROR", null, cancellationToken);
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                    await _logger.LogErrorAsync("Error: Invalid params - missing 'name' property", null, cancellationToken);
                    var paramsStr = JsonSerializer.Serialize(paramsElement, DefaultJsonOptions);
                    var paramsPreview = paramsStr.Length > 200 ? paramsStr.Substring(0, 200) + "..." : paramsStr;
                    await _logger.LogErrorAsync($"Request params: {paramsPreview}", null, cancellationToken);
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                }
                response.Result = null;
                response.Error = new McpError
                {
                    Code = -32602,
                    Message = "Invalid params: missing 'name' property",
                    Data = new
                    {
                        errorType = "InvalidRequest",
                        message = "The 'params' object is missing the required 'name' property",
                        suggestion = "Ensure the request includes 'params.name' specifying the tool to call"
                    }
                };
                return response;
            }

            toolName = nameElement.GetString();
            if (string.IsNullOrEmpty(toolName))
            {
                if (_logger != null)
                {
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                    await _logger.LogErrorAsync("INVALID REQUEST ERROR", null, cancellationToken);
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                    await _logger.LogErrorAsync("Error: Invalid params - 'name' is empty", null, cancellationToken);
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                }
                response.Result = null;
                response.Error = new McpError
                {
                    Code = -32602,
                    Message = "Invalid params: 'name' is empty",
                    Data = new
                    {
                        errorType = "InvalidRequest",
                        message = "The 'params.name' property is empty or null",
                        suggestion = "Provide a valid tool name in 'params.name'"
                    }
                };
                return response;
            }
            
            if (_logger != null)
                await _logger.LogInfoAsync($"RECEIVED: tools/call request for tool: {toolName}");

            DebugNdjsonLogger.Log(
                runId: "pre-fix",
                hypothesisId: "H1",
                location: "McpServerHost.HandleToolsCallAsync:toolName",
                message: "Parsed tool name",
                data: new { toolName });

            methodName = _toolMetadata.GetToolNameMapping(toolName);

            if (methodName == null || !_capabilities.TryGetValue(methodName, out var capability))
            {
                if (_logger != null)
                {
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                    await _logger.LogErrorAsync("TOOL NOT FOUND ERROR", null, cancellationToken);
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                    await _logger.LogErrorAsync($"Error: Tool not found: {toolName}", null, cancellationToken);
                    await _logger.LogErrorAsync($"Mapped capability: {methodName ?? "null"}", null, cancellationToken);
                    await _logger.LogErrorAsync($"Available capabilities: {string.Join(", ", _capabilities.Keys.Take(10))}...", null, cancellationToken);
                    await _logger.LogErrorAsync("", null, cancellationToken);
                    await _logger.LogErrorAsync("Suggested Actions:", null, cancellationToken);
                    await _logger.LogErrorAsync("  • Use 'list_capabilities' to see all available tools", null, cancellationToken);
                    await _logger.LogErrorAsync("  • Verify the tool name is spelled correctly", null, cancellationToken);
                    await _logger.LogErrorAsync("  • Check if the tool requires a specific connection or model state", null, cancellationToken);
                    await _logger.LogErrorAsync("═══════════════════════════════════════════════════════", null, cancellationToken);
                }
                response.Result = null;
                response.Error = new McpError
                {
                    Code = -32601,
                    Message = $"Tool not found: {toolName}",
                    Data = new
                    {
                        errorType = "ToolNotFound",
                        requestedTool = toolName,
                        mappedCapability = methodName,
                        suggestions = new[]
                        {
                            "Use 'list_capabilities' to see all available tools",
                            "Verify the tool name is spelled correctly",
                            "Check if the tool requires a specific connection or model state"
                        }
                    }
                };
                return response;
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"  Mapped tool '{toolName}' to capability '{methodName}'");

            if (DeprecatedToolNames.Contains(toolName))
            {
                _deprecatedToolTelemetry.RecordDeprecatedCall(toolName, ExtractCallerAgent(paramsElement));
                var replacement = _toolMetadata.GetReplacementHint(toolName);
                if (_logger != null)
                    await _logger.LogWarningAsync($"Deprecated tool '{toolName}' called — blocked. Replacement: {replacement}", cancellationToken);
                response.Error = new McpError
                {
                    Code = -32601,
                    Message = $"Tool '{toolName}' has been removed. Use '{replacement}' instead.",
                    Data = new
                    {
                        errorType = "DeprecatedTool",
                        deprecatedTool = toolName,
                        replacement,
                        migrationGuide = "Use pbi_connect, pbi_read, pbi_write_table, pbi_write_measure, or pbi_write_relationship."
                    }
                };
                return response;
            }

            DebugNdjsonLogger.Log(
                runId: "pre-fix",
                hypothesisId: "H2",
                location: "McpServerHost.HandleToolsCallAsync:mapped",
                message: "Mapped tool to method",
                data: new { toolName, methodName });

            // Extract arguments from params
            if (paramsElement.TryGetProperty("arguments", out var argsElement))
            {
                arguments = argsElement;
                DebugNdjsonLogger.Log(
                    runId: "pre-fix",
                    hypothesisId: "H2",
                    location: "McpServerHost.HandleToolsCallAsync:args",
                    message: "Extracted tool arguments",
                    data: new
                    {
                        toolName,
                        argsKind = argsElement.ValueKind.ToString(),
                        argsJson = argsElement.GetRawText()
                    });
                
                
                if (_logger != null)
                {
                    var argsStr = JsonSerializer.Serialize(argsElement, DefaultJsonOptions);
                    _ = _logger.LogInfoAsync($"  Arguments: {argsStr}");
                }
            }
            else
            {
                if (_logger != null)
                    _ = _logger.LogInfoAsync("  No arguments provided");
                DebugNdjsonLogger.Log(
                    runId: "pre-fix",
                    hypothesisId: "H2",
                    location: "McpServerHost.HandleToolsCallAsync:args",
                    message: "No arguments provided",
                    data: new { toolName });
            }

            if (_logger != null)
                _ = _logger.LogInfoAsync($"  Executing capability: {methodName}");

            if (UseNewPrerequisiteLifecycle && capability is ICapabilityWithPrerequisites capabilityWithPrereqs)
            {
                var correlationId = Guid.NewGuid().ToString("N")[..8];
                var prereqLogger = _prerequisiteLogger;

                if (prereqLogger != null)
                    await prereqLogger.LogPrerequisiteStartAsync(toolName, correlationId, cancellationToken);

                var prereqResult = await capabilityWithPrereqs.EnsurePrerequisitesAsync(argsElement, prereqLogger, cancellationToken);
                if (prereqResult.CorrelationId == null)
                    prereqResult = prereqResult with { CorrelationId = correlationId };

                if (prereqLogger != null)
                    await prereqLogger.LogPrerequisiteCompleteAsync(toolName, prereqResult, cancellationToken);

                if (!prereqResult.Success)
                {
                    response.Error = new McpError
                    {
                        Code = prereqResult.Severity == PrerequisiteSeverity.Critical ? -32003 : -32002,
                        Message = prereqResult.ErrorMessage ?? "Prerequisite check failed",
                        Data = new
                        {
                            severity = prereqResult.Severity.ToString(),
                            retryGuidance = prereqResult.RetryGuidance.ToString(),
                            failedStep = prereqResult.FailedStep?.StepId,
                            steps = prereqResult.Steps.Select(s => new { s.StepId, s.Success, s.ErrorMessage, s.TroubleshootingCommands }),
                            troubleshootingCommands = prereqResult.TroubleshootingCommands,
                            correlationId = prereqResult.CorrelationId
                        }
                    };
                    return response;
                }
            }
            // Auto-connect for ALL tools that require a connection
            // Strategy: .pbiagent-config.json (cached port) → port discovery → user-facing error
            if (RequiresConnection(capability) && _connectionManager != null)
            {
                if (!_connectionManager.TestConnection())
                {
                    var reconnected = await TryAutoConnectAsync(toolName, cancellationToken);
                    if (!reconnected)
                    {
                        return await CreateConnectionErrorResponseAsync(response, toolName, methodName, cancellationToken);
                    }
                }
            }

            // Extract progressToken from _meta if provided (MCP progress notification support)
            IProgressReporter? progressReporter = null;
            if (paramsElement.TryGetProperty("_meta", out var metaElement) &&
                metaElement.TryGetProperty("progressToken", out var progressTokenElement))
            {
                var progressToken = progressTokenElement.ValueKind == JsonValueKind.String 
                    ? progressTokenElement.GetString() 
                    : progressTokenElement.GetRawText();
                    
                if (!string.IsNullOrEmpty(progressToken))
                {
                    progressReporter = new McpProgressReporter(_output, _writeLock, progressToken, _logger);
                    if (_logger != null)
                        await _logger.LogInfoAsync($"  Progress reporting enabled with token: {progressToken}");
                }
            }

            // Set progress reporter on capabilities that support it
            if (progressReporter != null && capability is IProgressAwareCapability progressAwareCapability)
            {
                progressAwareCapability.SetProgressReporter(progressReporter);
                if (_logger != null)
                    await _logger.LogInfoAsync($"  Progress reporter set on {methodName}");
            }

            // Call the capability with global timeout
            DebugNdjsonLogger.Log(
                runId: "pre-fix",
                hypothesisId: "H1",
                location: "McpServerHost.HandleToolsCallAsync:dispatch",
                message: "Dispatching to capability",
                data: new
                {
                    toolName,
                    methodName,
                    capabilityType = capability.GetType().FullName
                });
            
            // Apply global tool timeout
            var timeout = GetToolTimeout(methodName);
            using var toolCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            toolCts.CancelAfter(timeout);
            
            object? result;

            // Check if this capability uses TOM and needs serialization
            bool usesTom = UsesTom(capability);

            if (usesTom)
            {
                // TOM operations must be serialized (TOM is not thread-safe)
                try
                {
                    await _tomSemaphore.WaitAsync(toolCts.Token);
                }
                catch (OperationCanceledException) when (toolCts.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
                {
                    throw new TimeoutException(
                        $"Tool '{toolName}' could not start within {timeout.TotalSeconds}s because a previous model operation " +
                        "is still running. The Analysis Services session may be unresponsive — wait for the operation to " +
                        "finish or reconnect with 'pbi_connect'.");
                }

                var tomGateTransferred = false;
                try
                {
                    result = await ExecuteWithHardTimeoutAsync(
                        capability, arguments, toolName, timeout, toolCts, cancellationToken,
                        onAbandoned: abandonedTask =>
                        {
                            // The capability is stuck in a call that ignores cancellation (sync TOM I/O).
                            // Keep the TOM gate held until it actually finishes: releasing now would let
                            // the next tool run concurrently with the stuck operation, and TOM is not
                            // thread-safe.
                            tomGateTransferred = true;
                            abandonedTask.ContinueWith(t =>
                            {
                                _ = t.Exception; // observe to avoid UnobservedTaskException
                                _tomSemaphore.Release();
                            }, TaskScheduler.Default);
                        });
                }
                finally
                {
                    if (!tomGateTransferred)
                        _tomSemaphore.Release();
                }
            }
            else
            {
                // Non-TOM operations can run concurrently
                result = await ExecuteWithHardTimeoutAsync(
                    capability, arguments, toolName, timeout, toolCts, cancellationToken, onAbandoned: null);
            }
            
            if (_logger != null)
            {
                var resultStr = JsonSerializer.Serialize(result, DefaultJsonOptions);
                var preview = resultStr.Length > 200 ? resultStr.Substring(0, 200) + "..." : resultStr;
                _ = _logger.LogInfoAsync($"  ✅ Capability executed successfully");
                _ = _logger.LogInfoAsync($"  Result preview: {preview}");
            }
            
            response.Error = null; // Clear error if result is set
            
            // Check if result has a formatted_output field - use it as primary text content
            // This provides properly formatted markdown output for display.
            var workspaceId = await ResolveWorkspaceIdAsync(arguments, cancellationToken).ConfigureAwait(false);
            var guardedResult = await ResponseSizeGuard.GuardAsync(
                result,
                toolName ?? "unknown_tool",
                workspaceId,
                graphId: null,
                _logger,
                cancellationToken);

            object contentPayload = guardedResult.SavedToFile
                ? new
                {
                    savedToFile = true,
                    filePath = guardedResult.FilePath,
                    fileSizeKB = guardedResult.FileSizeKB,
                    summary = guardedResult.Summary,
                    preview = guardedResult.Preview,
                    message = guardedResult.Message,
                    hint = "Use abis_core_workspace_read_metafile to read the full data."
                }
                : guardedResult.Data ?? result ?? new { };

            var resultJson = JsonSerializer.Serialize(contentPayload, DefaultJsonOptions);
            var contentList = new List<object>();
            
            try
            {
                using var resultDoc = JsonDocument.Parse(resultJson);
                if (resultDoc.RootElement.TryGetProperty("formatted_output", out var formattedOutput) &&
                    formattedOutput.ValueKind == JsonValueKind.String)
                {
                    var formattedText = formattedOutput.GetString();
                    if (!string.IsNullOrWhiteSpace(formattedText))
                    {
                        // Add formatted markdown as primary content
                        contentList.Add(new { type = "text", text = formattedText });
                        // Add JSON data as secondary content for programmatic access
                        contentList.Add(new { type = "text", text = $"\n---\n**Raw JSON Data:**\n```json\n{resultJson}\n```" });
                    }
                }
            }
            catch
            {
                // Fall through to default behavior
            }
            
            // Default: single JSON text block
            if (contentList.Count == 0)
            {
                contentList.Add(new { type = "text", text = resultJson });
            }
            
            response.Result = new
            {
                content = contentList.ToArray()
            };
            
            if (_logger != null)
                _ = _logger.LogInfoAsync($"SENDING: tools/call response for {toolName}");

            var successDurationMs = (int)Math.Max(0, (DateTime.UtcNow - toolStartTimeUtc).TotalMilliseconds);
            _ = EmitMcpTraceAsync(
                toolName: toolName ?? "unknown_tool",
                arguments: arguments,
                success: true,
                timestampUtc: toolStartTimeUtc,
                durationMs: successDurationMs,
                errorMessage: null,
                resultPreview: response.Result != null
                    ? JsonSerializer.Serialize(response.Result, DefaultJsonOptions)
                    : null);
        }
        catch (Exception ex)
        {
            // Extract comprehensive error details using TomErrorExtractor
            var errorDetails = TomErrorExtractor.ExtractError(ex);
            
            // Build comprehensive error message with operation context
            var errorMessage = ErrorMessageBuilder.BuildComprehensiveErrorMessage(toolName ?? "unknown", methodName, errorDetails, arguments);
            
            if (_logger != null)
            {
                await _logger.LogErrorAsync($"tools/call: Exception executing tool '{toolName}': {errorDetails.PrimaryMessage}", ex, cancellationToken);
                
                // Log detailed error information
                if (!string.IsNullOrEmpty(errorDetails.ComprehensiveMessage))
                {
                    await _logger.LogErrorAsync($"  Detailed error: {errorDetails.ComprehensiveMessage}", null, cancellationToken);
                }
                
                if (errorDetails.XmlaErrors.Any())
                {
                    foreach (var xmlaError in errorDetails.XmlaErrors)
                    {
                        await _logger.LogErrorAsync($"  XMLA Error [{xmlaError.Code}]: {xmlaError.Description}", null, cancellationToken);
                    }
                }
                
                if (errorDetails.AmoErrors.Any())
                {
                    foreach (var amoError in errorDetails.AmoErrors)
                    {
                        await _logger.LogErrorAsync($"  AMO Error [{amoError.Code}]: {amoError.Description}", null, cancellationToken);
                    }
                }
            }
            
            // Build structured error data
            var errorData = new
            {
                operation = toolName,
                capability = methodName,
                errorType = errorDetails.ErrorType,
                errorCode = errorDetails.ErrorCode?.ToString(),
                rawXmlaCode = errorDetails.RawXmlaCode,
                rawAmoCode = errorDetails.RawAmoCode,
                correlationId = errorDetails.CorrelationId,
                xmlaErrors = errorDetails.XmlaErrors.Select(e => new { code = e.Code, description = e.Description, source = e.Source }),
                amoErrors = errorDetails.AmoErrors.Select(e => new { code = e.Code, description = e.Description, location = e.Location }),
                innerMessages = errorDetails.InnerMessages,
                stackTrace = errorDetails.FullStackTrace
            };

            // MCP tool execution failures must travel inside the result with isError=true.
            // Sent as a JSON-RPC error instead, clients drop the diagnostic detail and surface
            // only a generic "Tool execution failed" — the agent never sees what went wrong.
            response.Error = null;
            response.Result = new
            {
                isError = true,
                content = new object[]
                {
                    new { type = "text", text = errorMessage },
                    new { type = "text", text = $"Error detail:\n```json\n{JsonSerializer.Serialize(errorData, DefaultJsonOptions)}\n```" }
                }
            };

            // Log comprehensive error response with all details for debugging
            if (_logger != null)
            {
                await _logger.LogErrorAsync($"═══════════════════════════════════════════════════════", null, cancellationToken);
                await _logger.LogErrorAsync($"TOOL EXECUTION ERROR - {toolName}", null, cancellationToken);
                await _logger.LogErrorAsync($"═══════════════════════════════════════════════════════", null, cancellationToken);
                await _logger.LogErrorAsync($"Tool: {toolName}", null, cancellationToken);
                await _logger.LogErrorAsync($"Capability: {methodName ?? "unknown"}", null, cancellationToken);
                
                // Log arguments that were used
                if (arguments.HasValue)
                {
                    try
                    {
                        var argsStr = JsonSerializer.Serialize(arguments.Value, DefaultJsonOptions);
                        var argsPreview = argsStr.Length > 500 ? argsStr.Substring(0, 500) + "..." : argsStr;
                        await _logger.LogErrorAsync($"Arguments: {argsPreview}", null, cancellationToken);
                    }
                    catch
                    {
                        await _logger.LogErrorAsync($"Arguments: (unable to serialize)", null, cancellationToken);
                    }
                }
                
                await _logger.LogErrorAsync($"Error Type: {errorDetails.ErrorType}", null, cancellationToken);
                await _logger.LogErrorAsync($"Error Code: {errorDetails.ErrorCode?.ToString() ?? "N/A"}", null, cancellationToken);
                if (!string.IsNullOrEmpty(errorDetails.CorrelationId))
                {
                    await _logger.LogErrorAsync($"Correlation ID: {errorDetails.CorrelationId}", null, cancellationToken);
                }
                await _logger.LogErrorAsync($"Primary Message: {errorDetails.PrimaryMessage}", null, cancellationToken);
                
                if (!string.IsNullOrEmpty(errorDetails.ComprehensiveMessage))
                {
                    await _logger.LogErrorAsync($"Comprehensive Message: {errorDetails.ComprehensiveMessage}", null, cancellationToken);
                }
                
                if (errorDetails.XmlaErrors.Any())
                {
                    await _logger.LogErrorAsync($"XMLA Errors ({errorDetails.XmlaErrors.Count}):", null, cancellationToken);
                    foreach (var xmlaError in errorDetails.XmlaErrors)
                    {
                        await _logger.LogErrorAsync($"  [{xmlaError.Code}] {xmlaError.Description}", null, cancellationToken);
                        if (!string.IsNullOrEmpty(xmlaError.Source))
                        {
                            await _logger.LogErrorAsync($"    Source: {xmlaError.Source}", null, cancellationToken);
                        }
                    }
                }
                
                if (errorDetails.AmoErrors.Any())
                {
                    await _logger.LogErrorAsync($"AMO Errors ({errorDetails.AmoErrors.Count}):", null, cancellationToken);
                    foreach (var amoError in errorDetails.AmoErrors)
                    {
                        await _logger.LogErrorAsync($"  [{amoError.Code}] {amoError.Description}", null, cancellationToken);
                        if (!string.IsNullOrEmpty(amoError.Location))
                        {
                            await _logger.LogErrorAsync($"    Location: {amoError.Location}", null, cancellationToken);
                        }
                    }
                }
                
                if (errorDetails.InnerMessages.Any())
                {
                    await _logger.LogErrorAsync($"Inner Exception Messages ({errorDetails.InnerMessages.Count}):", null, cancellationToken);
                    foreach (var innerMsg in errorDetails.InnerMessages)
                    {
                        await _logger.LogErrorAsync($"  - {innerMsg}", null, cancellationToken);
                    }
                }
                
                // Log the full error response that will be sent to client
                var errorResponseStr = JsonSerializer.Serialize(new
                {
                    isError = true,
                    message = errorMessage,
                    data = errorData
                }, IndentedSerializeOptions);
                await _logger.LogErrorAsync($"Error Response (sent to client):", null, cancellationToken);
                await _logger.LogErrorAsync(errorResponseStr, null, cancellationToken);
                await _logger.LogErrorAsync($"═══════════════════════════════════════════════════════", null, cancellationToken);
            }

            var failedDurationMs = (int)Math.Max(0, (DateTime.UtcNow - toolStartTimeUtc).TotalMilliseconds);
            _ = EmitMcpTraceAsync(
                toolName: toolName ?? "unknown_tool",
                arguments: arguments,
                success: false,
                timestampUtc: toolStartTimeUtc,
                durationMs: failedDurationMs,
                errorMessage: ex.Message,
                resultPreview: null);
        }
        return response;
    }

    /// <summary>
    /// Awaits a capability with a hard timeout. Sync TOM calls do not observe cancellation
    /// tokens, so cooperative cancellation alone can leave a request without any response —
    /// the client then waits on its own multi-minute timeout and the whole server appears
    /// crashed. Task.WhenAny guarantees a timely error response even when the underlying call
    /// is stuck; the still-running task is handed to <paramref name="onAbandoned"/> so the
    /// caller can defer cleanup (e.g. releasing the TOM gate) until it actually finishes.
    /// </summary>
    private static async Task<object?> ExecuteWithHardTimeoutAsync(
        IMcpCapability capability,
        JsonElement? arguments,
        string toolName,
        TimeSpan timeout,
        CancellationTokenSource toolCts,
        CancellationToken outerToken,
        Action<Task<object?>>? onAbandoned)
    {
        var handleTask = capability.HandleAsync(arguments, toolCts.Token);
        var timeoutTask = Task.Delay(Timeout.InfiniteTimeSpan, toolCts.Token);

        var completed = await Task.WhenAny(handleTask, timeoutTask);
        if (completed != handleTask)
        {
            if (onAbandoned != null)
                onAbandoned(handleTask);
            else
                _ = handleTask.ContinueWith(t => _ = t.Exception, TaskScheduler.Default);

            outerToken.ThrowIfCancellationRequested();
            throw new TimeoutException(
                $"Tool '{toolName}' exceeded timeout of {timeout.TotalSeconds}s and the underlying model operation is " +
                "still running. If subsequent calls also time out, the Analysis Services session is likely " +
                "unresponsive — reconnect with 'pbi_connect'.");
        }

        try
        {
            return await handleTask;
        }
        catch (OperationCanceledException) when (toolCts.IsCancellationRequested && !outerToken.IsCancellationRequested)
        {
            // Tool timeout exceeded
            throw new TimeoutException($"Tool '{toolName}' exceeded timeout of {timeout.TotalSeconds}s");
        }
    }

    private static string? ResolveResponseToolName(McpRequest request)
    {
        if (!string.Equals(request.Method, "tools/call", StringComparison.OrdinalIgnoreCase))
            return request.Method;

        if (request.Params == null)
            return "tools/call";

        JsonElement paramsElement;
        if (request.Params is JsonElement je)
        {
            paramsElement = je;
        }
        else
        {
            var paramsJson = JsonSerializer.Serialize(request.Params, DefaultJsonOptions);
            paramsElement = JsonSerializer.Deserialize<JsonElement>(paramsJson, DefaultJsonOptions);
        }

        if (!paramsElement.TryGetProperty("name", out var nameElement) || nameElement.ValueKind != JsonValueKind.String)
            return "tools/call";

        return nameElement.GetString() ?? "tools/call";
    }

    private static string CategorizeTool(string toolName)
    {
        if (string.IsNullOrWhiteSpace(toolName))
            return "other";

        if (toolName.StartsWith("report_", StringComparison.OrdinalIgnoreCase))
            return "reporting";
        if (toolName.StartsWith("reporting_", StringComparison.OrdinalIgnoreCase))
            return "reporting";

        if (toolName.StartsWith("run_", StringComparison.OrdinalIgnoreCase))
            return "analysis";
        if (toolName.StartsWith("analyze_", StringComparison.OrdinalIgnoreCase))
            return "analysis";
        if (toolName.StartsWith("validate_", StringComparison.OrdinalIgnoreCase))
            return "analysis";
        if (toolName.StartsWith("trace_", StringComparison.OrdinalIgnoreCase))
            return "analysis";
        if (toolName.StartsWith("model_health", StringComparison.OrdinalIgnoreCase) ||
            toolName.StartsWith("model_diff", StringComparison.OrdinalIgnoreCase) ||
            toolName.StartsWith("pbi_profile_", StringComparison.OrdinalIgnoreCase) ||
            toolName.StartsWith("generate_optimization_", StringComparison.OrdinalIgnoreCase) ||
            toolName.StartsWith("model_compress", StringComparison.OrdinalIgnoreCase) ||
            toolName.StartsWith("enrich_abis_graph", StringComparison.OrdinalIgnoreCase))
            return "analysis";

        if (toolName.Equals("list_ports", StringComparison.OrdinalIgnoreCase) ||
            toolName.Equals("connect_model", StringComparison.OrdinalIgnoreCase) ||
            toolName.Equals("test_connection", StringComparison.OrdinalIgnoreCase) ||
            toolName.Equals("model_info", StringComparison.OrdinalIgnoreCase))
            return "connection";

        if (toolName.StartsWith("write_", StringComparison.OrdinalIgnoreCase) || toolName.Contains("create", StringComparison.OrdinalIgnoreCase))
            return "write";
        if (toolName.StartsWith("model_", StringComparison.OrdinalIgnoreCase))
            return "model";
        if (toolName.StartsWith("abis_", StringComparison.OrdinalIgnoreCase))
            return "other";
        return "other";
    }

    private static string? TryExtractWorkspaceId(JsonElement? args)
    {
        if (!args.HasValue)
            return null;

        return FindStringValueByKey(args.Value, "workspaceId", 4)
            ?? FindStringValueByKey(args.Value, "workspace_id", 4);
    }

    private async Task<string?> ResolveWorkspaceIdAsync(JsonElement? args, CancellationToken cancellationToken)
    {
        var workspaceId = TryExtractWorkspaceId(args)
            ?? _currentWorkspaceService?.TryGetCachedWorkspaceId();
        if (!string.IsNullOrWhiteSpace(workspaceId))
            return workspaceId;

        if (_currentWorkspaceService == null)
            return null;

        try
        {
            var context = await _currentWorkspaceService.GetFullContextAsync(cancellationToken).ConfigureAwait(false);
            return string.IsNullOrWhiteSpace(context.WorkspaceId) ? null : context.WorkspaceId;
        }
        catch (Exception ex)
        {
            if (_logger != null)
            {
                await _logger.LogWarningAsync(
                    $"[McpServerHost] Unable to resolve workspaceId from ABIS context: {ex.Message}",
                    cancellationToken);
            }

            return null;
        }
    }

    private static string? FindStringValueByKey(JsonElement element, string key, int maxDepth)
    {
        if (maxDepth < 0)
            return null;

        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty(key, out var direct) && direct.ValueKind == JsonValueKind.String)
            {
                var value = direct.GetString();
                if (!string.IsNullOrWhiteSpace(value))
                    return value;
            }

            foreach (var prop in element.EnumerateObject())
            {
                var nested = FindStringValueByKey(prop.Value, key, maxDepth - 1);
                if (!string.IsNullOrWhiteSpace(nested))
                    return nested;
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in element.EnumerateArray())
            {
                var nested = FindStringValueByKey(item, key, maxDepth - 1);
                if (!string.IsNullOrWhiteSpace(nested))
                    return nested;
            }
        }

        return null;
    }

    private async Task EmitMcpTraceAsync(
        string toolName,
        JsonElement? arguments,
        bool success,
        DateTime timestampUtc,
        int durationMs,
        string? errorMessage,
        string? resultPreview)
    {
        try
        {
            var argsJson = arguments.HasValue
                ? JsonSerializer.Serialize(arguments.Value, DefaultJsonOptions)
                : "{}";

            var throughputFactor = Math.Round((double)durationMs / DefaultExpectedDurationMs, 3);
            var tracePayload = new
            {
                serverName = SidecarServerName,
                toolName,
                argumentsJson = argsJson.Length > 10240 ? argsJson[..10240] : argsJson,
                category = CategorizeTool(toolName),
                timestamp = timestampUtc.ToString("o"),
                durationMs,
                success,
                errorMessage,
                resultPreview = string.IsNullOrEmpty(resultPreview)
                    ? null
                    : (resultPreview.Length > 500 ? resultPreview[..500] : resultPreview),
                workspaceId = TryExtractWorkspaceId(arguments),
                billingRatePerCall = DefaultBillingRatePerCall,
                billingCurrency = BillingCurrency,
                billingUnit = BillingUnit,
                billingConfigVersion = BillingConfigVersion,
                throughputFactor
            };

            var traceUrl = $"{AutodocConstants.AbisBridgeUrl}{TraceEndpoint}";
            var content = new StringContent(
                JsonSerializer.Serialize(tracePayload, ResponseSerializeOptions),
                Encoding.UTF8,
                "application/json");

            using var response = await TraceHttpClient.PostAsync(traceUrl, content);
            if (!response.IsSuccessStatusCode && _logger != null)
            {
                await _logger.LogWarningAsync(
                    $"[Trace] Failed to emit sidecar trace for '{toolName}': HTTP {(int)response.StatusCode}");
            }
        }
        catch (Exception ex)
        {
            if (_logger != null)
            {
                await _logger.LogWarningAsync($"[Trace] Failed to emit sidecar trace for '{toolName}': {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Handles resources/list request
    /// </summary>
    private async Task<McpResponse> HandleResourcesListAsync(McpRequest request)
    {
        var resources = new List<object>
        {
            new
            {
                uri = "model_schema",
                name = "Model Schema",
                description = "Table list, column list, measure summary, and relationships for the connected Power BI model",
                mimeType = "application/json"
            },
            new
            {
                uri = "dax_examples",
                name = "DAX Examples",
                description = "DAX syntax examples, common patterns, query templates, and best practices",
                mimeType = "application/json"
            },
            new
            {
                uri = "measure_catalog",
                name = "Measure Catalog",
                description = "Common business measures, naming convention patterns, formatting rules, and calculation templates",
                mimeType = "application/json"
            },
            new
            {
                uri = "relationship_schema",
                name = "Relationship Schema",
                description = "Explains relationship metadata fields, cardinalities, and cross-filter directions",
                mimeType = "application/json"
            },
            new
            {
                uri = "relationship_best_practices",
                name = "Relationship Best Practices",
                description = "Star schema rules, snowflake risks, join pitfalls, bidirectional filter risks, M2M modeling, and RLS boundary rules",
                mimeType = "application/json"
            },
            new
            {
                uri = "powerquery_examples",
                name = "Power Query Examples",
                description = "Examples of Power Query M functions, parameters, merges, and common patterns",
                mimeType = "application/json"
            }
        };

        if (SectionCache.HasDocument)
        {
            resources.Add(new
            {
                uri = "autodoc://latest",
                name = "Latest Auto-Documentation",
                description = "Fetch the full documentation generated by the last auto_document_project run",
                mimeType = "text/markdown"
            });

            resources.Add(new
            {
                uri = "autodoc://manifest",
                name = "Auto-Documentation Manifest",
                description = "Section manifest for the last documentation run. Use resources/read with autodoc://section/{id} to fetch sections.",
                mimeType = "application/json"
            });

            try
            {
                var (_, manifests, _) = SectionCache.Get();
                var documentIds = manifests.Select(m => m.DocumentId).Distinct(StringComparer.OrdinalIgnoreCase);

                foreach (var docId in documentIds)
                {
                    resources.Add(new
                    {
                        uri = $"autodoc://document/{docId}",
                        name = $"Auto-Documentation ({docId})",
                        description = $"Fetch document content for '{docId}' from the last auto_document_project run",
                        mimeType = "text/markdown"
                    });
                }
            }
            catch
            {
                // If cache retrieval fails, skip autodoc resource listing
            }
        }

        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = request.Id,
            Result = new { resources = resources.ToArray() }
        };

        if (_logger != null)
            await _logger.LogInfoAsync($"Returning {resources.Count} resources");

        return response;
    }

    /// <summary>
    /// Handles resources/read request
    /// </summary>
    private async Task<McpResponse> HandleResourcesReadAsync(McpRequest request, CancellationToken cancellationToken)
    {
        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = request.Id
        };

        try
        {
            string? uri = null;
            if (request.Params != null)
            {
                var paramsJson = JsonSerializer.Serialize(request.Params, DefaultJsonOptions);
                var paramsElement = JsonSerializer.Deserialize<JsonElement>(paramsJson, DefaultJsonOptions);
                if (paramsElement.TryGetProperty("uri", out var uriElement))
                {
                    uri = uriElement.GetString();
                }
            }

            if (string.IsNullOrEmpty(uri))
            {
                response.Error = new McpError
                {
                    Code = -32602,
                    Message = "Invalid params: 'uri' is required"
                };
                return response;
            }

            if (uri.StartsWith("autodoc://", StringComparison.OrdinalIgnoreCase))
            {
                var autodocContent = await GetAutodocResourceAsync(uri, cancellationToken);
                response.Result = new
                {
                    content = new object[]
                    {
                        new { type = "text", text = autodocContent }
                    }
                };
                return response;
            }

            var resourceContent = await _resourceProvider.GetResourceContentAsync(uri, cancellationToken);

            if (resourceContent == null)
            {
                response.Error = new McpError
                {
                    Code = -32601,
                    Message = $"Resource not found: {uri}"
                };
                return response;
            }

            response.Result = new
            {
                contents = new[]
                {
                    new
                    {
                        uri = uri,
                        mimeType = "application/json",
                        text = JsonSerializer.Serialize(resourceContent, DefaultJsonOptions)
                    }
                }
            };

            if (_logger != null)
                await _logger.LogInfoAsync($"Returning resource: {uri}");

            return response;
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"resources/read: Exception: {ex.Message}", ex, cancellationToken);
            response.Error = new McpError
            {
                Code = -32000,
                Message = ex.Message,
                Data = ex.ToString()
            };
            return response;
        }
    }

    /// <summary>
    /// Handles a JSON-RPC notification (no response)
    /// </summary>
    private Task HandleNotificationAsync(McpRequest request, CancellationToken cancellationToken)
    {
        if (request.Method == "exit")
        {
            _running = false;
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Sends a JSON-RPC response
    /// </summary>
    private async Task SendResponseAsync(McpResponse response, string? responseToolName = null)
    {
        var json = JsonSerializer.Serialize(response, ResponseSerializeOptions);
        var responseSize = json.Length;
        
        if (_logger != null)
        {
            if (responseSize > ResponseSizeGuard.MaxResponseSizeBytes)
            {
                await _logger.LogWarningAsync(
                    $"⚠️ Large response detected for '{responseToolName ?? "unknown"}': {responseSize:N0} bytes.");
            }
            await _logger.LogDebugAsync(
                $"Response size ({responseToolName ?? "unknown"}): {responseSize:N0} bytes");
        }

        // Requests are processed concurrently (up to 4); interleaved writes would corrupt the
        // newline-delimited JSON-RPC stream and desynchronize the client. Same lock as
        // SendSamplingRequestAsync and McpProgressReporter.
        lock (_writeLock)
        {
            _output.WriteLine(json);
            _output.Flush();
        }
    }

    /// <summary>
    /// Sends an error response
    /// </summary>
    private async Task SendErrorResponseAsync(object? id, int code, string message, Exception? ex)
    {
        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = id,
            Error = new McpError
            {
                Code = code,
                Message = message,
                Data = ex?.ToString()
            }
        };

        await SendResponseAsync(response, "jsonrpc_error");
    }

    /// <summary>
    /// Sends a notification
    /// </summary>
    private Task SendNotificationAsync(string method, object? parameters)
    {
        var notification = new McpNotification
        {
            JsonRpc = "2.0",
            Method = method,
            Params = parameters
        };

        var json = JsonSerializer.Serialize(notification, NotificationSerializeOptions);

        lock (_writeLock)
        {
            _output.WriteLine(json);
            _output.Flush();
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Creates a standardized connection error response
    /// </summary>
    private async Task<McpResponse> CreateConnectionErrorResponseAsync(
        McpResponse response,
        string toolName,
        string methodName,
        CancellationToken cancellationToken)
    {
        // Check if a .pbiagent-config.json exists to provide context-aware error
        PbiAgentConfig? staleConfig = null;
        try { staleConfig = await _agentConfigService.TryReadLatestConfigAsync(cancellationToken); } catch { /* best effort */ }

        var hasStaleConfig = staleConfig?.PowerBi?.Port != null;
        var errorMessage = hasStaleConfig
            ? $"Connection failed. Cached .pbiagent-config.json has port {staleConfig!.PowerBi!.Port} but it is no longer responding — Power BI Desktop may have restarted on a different port. Please confirm: should I rediscover the connection (run 'pbi_connect') or is Power BI Desktop not running?"
            : "No Power BI Desktop model is connected. Open a .pbix file in Power BI Desktop, wait until the model has loaded, then call 'pbi_connect'. (With ABIS: the PBIAGENT#000 bootstrap connects and caches the connection.)";

        if (_logger != null)
        {
            await _logger.LogErrorAsync($"═══════════════════════════════════════════════════════", null, cancellationToken);
            await _logger.LogErrorAsync($"CONNECTION ERROR - {toolName}", null, cancellationToken);
            await _logger.LogErrorAsync($"═══════════════════════════════════════════════════════", null, cancellationToken);
            await _logger.LogErrorAsync($"Tool: {toolName} | Capability: {methodName}", null, cancellationToken);
            await _logger.LogErrorAsync($"Cached config: {(hasStaleConfig ? $"port={staleConfig!.PowerBi!.Port} (stale)" : "none")}", null, cancellationToken);
            await _logger.LogErrorAsync($"═══════════════════════════════════════════════════════", null, cancellationToken);
        }
        
        response.Result = null;
        response.Error = new McpError
        {
            Code = -32001,
            Message = errorMessage,
            Data = new
            {
                operation = toolName,
                capability = methodName,
                errorType = "ConnectionError",
                autoReconnectAttempted = true,
                hasCachedConfig = hasStaleConfig,
                cachedPort = staleConfig?.PowerBi?.Port,
                cachedWorkspaceId = staleConfig?.WorkspaceId,
                suggestions = hasStaleConfig
                    ? new[]
                    {
                        "Run 'pbi_connect' to rediscover and reconnect",
                        "Verify Power BI Desktop is running with the same .pbix file",
                        "With ABIS: run the PBIAGENT#000 bootstrap to cache the new connection"
                    }
                    : new[]
                    {
                        "Open a .pbix file in Power BI Desktop and wait until the model has loaded",
                        "Call 'pbi_connect' to connect",
                        "Use 'list_ports' to see the open Power BI Desktop models",
                        "With ABIS: run the PBIAGENT#000 bootstrap to connect and cache the connection"
                    }
            }
        };
        return response;
    }

    /// <summary>
    /// Layered auto-connect: .pbiagent-config.json (cached port) → port discovery → false.
    /// Returns true if connection was established.
    /// </summary>
    private async Task<bool> TryAutoConnectAsync(string toolName, CancellationToken cancellationToken)
    {
        // Layer 1: Try .pbiagent-config.json (fast — no scanning, just reads cached port)
        try
        {
            var config = await _agentConfigService.TryReadLatestConfigAsync(cancellationToken);
            if (config?.PowerBi?.Port != null)
            {
                var cachedServer = $"localhost:{config.PowerBi.Port}";
                if (_logger != null)
                    await _logger.LogInfoAsync($"[AutoConnect] Found .pbiagent-config.json (workspace={config.WorkspaceId}, port={config.PowerBi.Port}). Trying cached connection for '{toolName}'...", cancellationToken);

                _connectionManager!.ConnectionString = cachedServer;
                if (_connectionManager.TestConnection())
                {
                    if (_logger != null)
                        await _logger.LogInfoAsync($"[AutoConnect] Reconnected via .pbiagent-config.json at {cachedServer} for '{toolName}'", cancellationToken);
                    return true;
                }

                if (_logger != null)
                    await _logger.LogWarningAsync($"[AutoConnect] Cached port {config.PowerBi.Port} is stale (Power BI Desktop may have restarted). Falling back to port discovery.", cancellationToken);
            }
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogWarningAsync($"[AutoConnect] .pbiagent-config.json read failed: {ex.Message}", cancellationToken);
        }

        // Layer 2: Port discovery fallback
        if (_portDiscovery != null)
        {
            try
            {
                if (_logger != null)
                    await _logger.LogInfoAsync($"[AutoConnect] No cached config or port stale. Attempting port discovery for '{toolName}'...", cancellationToken);

                var discoveredPort = _portDiscovery.DiscoverPort();
                if (!string.IsNullOrEmpty(discoveredPort))
                {
                    var server = discoveredPort.Contains(':') ? discoveredPort : $"localhost:{discoveredPort}";
                    _connectionManager!.ConnectionString = server;

                    if (_connectionManager.TestConnection())
                    {
                        if (_logger != null)
                            await _logger.LogInfoAsync($"[AutoConnect] Connected via port discovery at {server} for '{toolName}'. TIP: Run PBIAGENT#000 bootstrap to cache this connection.", cancellationToken);
                        return true;
                    }

                    if (_logger != null)
                        await _logger.LogWarningAsync($"[AutoConnect] Discovered port {server} but connection test failed for '{toolName}'", cancellationToken);
                }
                else if (_logger != null)
                {
                    await _logger.LogWarningAsync($"[AutoConnect] No Power BI Desktop instance found for '{toolName}'", cancellationToken);
                }
            }
            catch (Exception ex)
            {
                if (_logger != null)
                    await _logger.LogWarningAsync($"[AutoConnect] Port discovery failed for '{toolName}': {ex.Message}", cancellationToken);
            }
        }

        return false;
    }

    private static string? ExtractCallerAgent(JsonElement paramsElement)
    {
        if (paramsElement.TryGetProperty("_meta", out var metaElement) && metaElement.ValueKind == JsonValueKind.Object)
        {
            if (metaElement.TryGetProperty("agentId", out var agentId) && agentId.ValueKind == JsonValueKind.String)
            {
                return agentId.GetString();
            }

            if (metaElement.TryGetProperty("caller", out var caller) && caller.ValueKind == JsonValueKind.String)
            {
                return caller.GetString();
            }
        }

        return null;
    }

    /// <summary>
    /// Stops the server
    /// </summary>
    public void Stop()
    {
        _running = false;
    }
}




