using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Contracts;
using PbiMcpServer.Infrastructure.Logging;

namespace PbiMcpServer.Bootstrap;

/// <summary>
/// HTTP server for MCP JSON-RPC requests.
/// Enables external MCP clients (like ABIS Core MCP) to call Power BI sidecar tools via HTTP.
/// Runs alongside the stdio transport used by Claude Desktop.
///
/// The endpoint is for local tools, not for web pages. Browsers attach an Origin header to every
/// cross-origin request that can change state; local callers (abis-core, curl, test clients) do not.
/// A request that carries an Origin is refused unless that exact origin was allow-listed at startup.
/// </summary>
public class HttpMcpServer : IDisposable
{
    private readonly HttpListener _listener;
    private readonly McpServerHost _mcpHost;
    private readonly FileLogger? _logger;
    private readonly int _port;
    private readonly HashSet<string> _allowedOrigins;
    private readonly int _maxRequestBodyBytes;
    private CancellationTokenSource? _cts;
    private Task? _listenerTask;
    private bool _disposed;

    // JSON options for request/response handling
    private static readonly JsonSerializerOptions RequestOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly JsonSerializerOptions ResponseOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    /// <summary>Environment variable holding a comma-separated list of web origins allowed to call the endpoint.</summary>
    public const string AllowedOriginsEnvironmentVariable = "POWERBI_MCP_HTTP_ALLOWED_ORIGINS";

    /// <summary>Largest JSON-RPC request body accepted over HTTP.</summary>
    public const int DefaultMaxRequestBodyBytes = 32 * 1024 * 1024;

    public int Port => _port;
    public bool IsRunning => _listenerTask != null && !_listenerTask.IsCompleted;

    public HttpMcpServer(
        McpServerHost mcpHost,
        int port,
        FileLogger? logger = null,
        IEnumerable<string>? allowedOrigins = null,
        int maxRequestBodyBytes = DefaultMaxRequestBodyBytes)
    {
        _mcpHost = mcpHost ?? throw new ArgumentNullException(nameof(mcpHost));
        _port = port;
        _logger = logger;
        _allowedOrigins = new HashSet<string>(
            allowedOrigins ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        _maxRequestBodyBytes = maxRequestBodyBytes;
        
        _listener = new HttpListener();
        _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        _listener.Prefixes.Add($"http://localhost:{port}/");
    }

    /// <summary>
    /// Parses the allow-list of web origins (for example "http://localhost:5173,app://abis").
    /// Entries must be exact origins. "*" and "null" are dropped: a wildcard would re-open the endpoint
    /// to every web page, and "null" is what sandboxed frames and file:// pages send.
    /// </summary>
    public static IReadOnlyList<string> ParseAllowedOrigins(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return Array.Empty<string>();

        return raw
            .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(origin => origin.TrimEnd('/'))
            .Where(origin => origin.Length > 0 && origin != "*" &&
                             !origin.Equals("null", StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>
    /// Starts the HTTP server in the background.
    /// </summary>
    public async Task StartAsync()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(HttpMcpServer));

        if (IsRunning)
            return;

        try
        {
            _listener.Start();
            _cts = new CancellationTokenSource();
            _listenerTask = ListenAsync(_cts.Token);

            if (_logger != null)
            {
                await _logger.LogInfoAsync($"═══════════════════════════════════════════════════════");
                await _logger.LogInfoAsync($"HTTP MCP Server started on port {_port}");
                await _logger.LogInfoAsync($"Endpoint: http://127.0.0.1:{_port}");
                await _logger.LogInfoAsync($"Protocol: JSON-RPC 2.0 (MCP compatible)");
                await _logger.LogInfoAsync($"═══════════════════════════════════════════════════════");
            }

            // Also write to stderr for visibility
            await Console.Error.WriteLineAsync($"HTTP MCP Server started on port {_port}");
            await Console.Error.WriteLineAsync($"Endpoint: http://127.0.0.1:{_port}");
        }
        catch (HttpListenerException ex) when (ex.ErrorCode == 5) // Access denied
        {
            var errorMsg = $"HTTP Server failed to start on port {_port}: Access denied. " +
                          $"Try running as Administrator or use a different port (>1024).";
            if (_logger != null)
                await _logger.LogErrorAsync(errorMsg);
            throw new InvalidOperationException(errorMsg, ex);
        }
        catch (HttpListenerException ex) when (ex.ErrorCode == 183 || ex.ErrorCode == 32) // Port in use
        {
            var errorMsg = $"HTTP Server failed to start: Port {_port} is already in use. " +
                          $"Try a different port with --http-port <port>";
            if (_logger != null)
                await _logger.LogErrorAsync(errorMsg);
            throw new InvalidOperationException(errorMsg, ex);
        }
    }

    /// <summary>
    /// Stops the HTTP server gracefully.
    /// </summary>
    public async Task StopAsync()
    {
        if (_cts != null && !_cts.IsCancellationRequested)
        {
            _cts.Cancel();
        }

        _listener.Stop();

        if (_listenerTask != null)
        {
            try
            {
                await _listenerTask;
            }
            catch (OperationCanceledException)
            {
                // Expected during shutdown
            }
        }

        if (_logger != null)
            await _logger.LogInfoAsync($"HTTP MCP Server stopped");
    }

    private async Task ListenAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _listener.IsListening)
        {
            try
            {
                var context = await _listener.GetContextAsync().WaitAsync(cancellationToken);
                // Handle each request without blocking the listener
                _ = HandleRequestAsync(context, cancellationToken);
            }
            catch (HttpListenerException) when (cancellationToken.IsCancellationRequested)
            {
                // Expected during shutdown
                break;
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                if (_logger != null)
                    await _logger.LogErrorAsync($"HTTP listener error: {ex.Message}");
            }
        }
    }

    private async Task HandleRequestAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        var response = context.Response;

        try
        {
            // Refuse web pages before looking at anything else, including the preflight and the body.
            var origin = request.Headers["Origin"];
            if (!string.IsNullOrEmpty(origin))
            {
                if (!_allowedOrigins.Contains(origin))
                {
                    if (_logger != null)
                        await _logger.LogWarningAsync(
                            $"[HTTP] Refused {request.HttpMethod} from web origin '{SanitizeForLog(origin)}'. " +
                            $"Set {AllowedOriginsEnvironmentVariable} to allow a specific origin.");

                    response.StatusCode = 403;
                    await WriteJsonResponseAsync(response, new
                    {
                        jsonrpc = "2.0",
                        error = new { code = -32600, message = "Requests from web origins are not allowed." },
                        id = (object?)null
                    });
                    return;
                }

                // Allow-listed origin: answer CORS for that origin only, never with a wildcard.
                response.Headers.Add("Access-Control-Allow-Origin", origin);
                response.Headers.Add("Vary", "Origin");
                response.Headers.Add("Access-Control-Allow-Methods", "POST, OPTIONS");
                response.Headers.Add("Access-Control-Allow-Headers", "Content-Type");
            }

            // Handle CORS preflight
            if (request.HttpMethod == "OPTIONS")
            {
                response.StatusCode = 204;
                response.Close();
                return;
            }

            // Handle health check
            if (request.HttpMethod == "GET" && request.Url?.AbsolutePath == "/health")
            {
                await WriteJsonResponseAsync(response, new { status = "healthy", port = _port, server = "powerbi-desktop-mcp" });
                return;
            }

            // Only accept POST for JSON-RPC
            if (request.HttpMethod != "POST")
            {
                response.StatusCode = 405;
                await WriteJsonResponseAsync(response, new
                {
                    jsonrpc = "2.0",
                    error = new { code = -32600, message = "Method not allowed. Use POST for JSON-RPC requests." },
                    id = (object?)null
                });
                return;
            }

            // Read and parse JSON-RPC request
            var requestBody = await ReadBodyAsync(request, _maxRequestBodyBytes, cancellationToken);
            if (requestBody == null)
            {
                response.StatusCode = 413;
                await WriteJsonResponseAsync(response, new
                {
                    jsonrpc = "2.0",
                    error = new { code = -32600, message = $"Request body is larger than {_maxRequestBodyBytes} bytes." },
                    id = (object?)null
                });
                return;
            }

            if (_logger != null)
                await _logger.LogInfoAsync($"[HTTP] Received request: {(requestBody.Length > 500 ? requestBody[..500] + "..." : requestBody)}");

            McpRequest? mcpRequest;
            try
            {
                mcpRequest = JsonSerializer.Deserialize<McpRequest>(requestBody, RequestOptions);
            }
            catch (JsonException ex)
            {
                response.StatusCode = 400;
                await WriteJsonResponseAsync(response, new
                {
                    jsonrpc = "2.0",
                    error = new { code = -32700, message = $"Parse error: {ex.Message}" },
                    id = (object?)null
                });
                return;
            }

            if (mcpRequest == null)
            {
                response.StatusCode = 400;
                await WriteJsonResponseAsync(response, new
                {
                    jsonrpc = "2.0",
                    error = new { code = -32600, message = "Invalid request: request body is null" },
                    id = (object?)null
                });
                return;
            }

            // Route to MCP server host for processing
            var mcpResponse = await _mcpHost.HandleHttpRequestAsync(mcpRequest, cancellationToken);

            // Write response
            await WriteJsonResponseAsync(response, mcpResponse);

            if (_logger != null)
            {
                var responseStr = JsonSerializer.Serialize(mcpResponse, ResponseOptions);
                var preview = responseStr.Length > 200 ? responseStr[..200] + "..." : responseStr;
                await _logger.LogInfoAsync($"[HTTP] Sent response: {preview}");
            }
        }
        catch (Exception ex)
        {
            if (_logger != null)
                await _logger.LogErrorAsync($"[HTTP] Request handling error: {ex.Message}", ex);

            response.StatusCode = 500;
            await WriteJsonResponseAsync(response, new
            {
                jsonrpc = "2.0",
                error = new { code = -32000, message = ex.Message },
                id = (object?)null
            });
        }
        finally
        {
            response.Close();
        }
    }

    /// <summary>
    /// Reads the request body, or returns null when it is larger than <paramref name="maxBytes"/>.
    /// </summary>
    private static async Task<string?> ReadBodyAsync(HttpListenerRequest request, int maxBytes, CancellationToken cancellationToken)
    {
        if (request.ContentLength64 > maxBytes)
            return null;

        // Content-Length is absent for chunked bodies, so the limit is enforced while reading too.
        // A character is at least one byte, so more than maxBytes characters is always over the limit.
        using var reader = new StreamReader(request.InputStream, request.ContentEncoding);
        var body = new StringBuilder();
        var buffer = new char[8192];
        int read;
        while ((read = await reader.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            body.Append(buffer, 0, read);
            if (body.Length > maxBytes)
                return null;
        }

        return body.ToString();
    }

    private static string SanitizeForLog(string value)
    {
        var cleaned = new string(value.Where(c => !char.IsControl(c)).ToArray());
        return cleaned.Length > 200 ? cleaned[..200] + "..." : cleaned;
    }

    private static async Task WriteJsonResponseAsync(HttpListenerResponse response, object data)
    {
        response.ContentType = "application/json";
        var json = JsonSerializer.Serialize(data, ResponseOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes);
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        _cts?.Cancel();
        _listener.Close();
        _cts?.Dispose();
    }
}
