using System;
using System.Net;
using System.Net.Mime;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using Microsoft.Extensions.Logging;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Models.Documentation;

namespace PbiMcpServer.Services.Documentation;

/// <summary>
/// Lightweight client for ABIS bridge health and slice retrieval with retry and lock detection.
/// </summary>
public class AbisBridgeClient
{
    private readonly HttpClient _httpClient;
    private readonly ILogger<AbisBridgeClient>? _logger;
    private readonly FileLogger? _fileLogger;
    private readonly JsonSerializerOptions _serializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public AbisBridgeClient(
        HttpClient httpClient,
        ILogger<AbisBridgeClient>? logger = null,
        FileLogger? fileLogger = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _logger = logger;
        _fileLogger = fileLogger;

        if (_httpClient.BaseAddress == null)
        {
            _httpClient.BaseAddress = new Uri(AutodocConstants.AbisBridgeUrl);
        }

        if (_httpClient.Timeout == default)
        {
            _httpClient.Timeout = AutodocConstants.BridgeHttpTimeout;
        }
    }

    public async Task<AbisHealthResult> CheckHealthAsync(CancellationToken cancellationToken)
    {
        var result = new AbisHealthResult();

        try
        {
            await LogInfoAsync("Checking ABIS bridge health...", cancellationToken);

            var response = await _httpClient.GetAsync(AutodocConstants.BridgeHealthEndpoint, cancellationToken);
            result.StatusCode = (int)response.StatusCode;

            if (response.IsSuccessStatusCode)
            {
                // Base health is OK; now validate toonReport readiness (optional - for report visual analysis).
                await LogInfoAsync("ABIS bridge health check succeeded. Validating toonReport readiness...", cancellationToken);

                var (ready, workspaceCount, currentWorkspaceId, detail) = await ValidateToonReportAsync(cancellationToken);
                result.ToonReportReady = ready;
                result.ToonReportWorkspaceCount = workspaceCount;
                result.ToonReportCurrentWorkspaceId = currentWorkspaceId;

                // IMPORTANT: toonReport is OPTIONAL - it may be empty if no report has been loaded yet.
                // Health check should pass even if toonReport is not ready (visual analysis will be skipped).
                if (!ready)
                {
                    result.Success = true;  // ✅ FIX: Pass health check even if toonReport is not ready
                    result.Message = $"ABIS bridge healthy. Note: toonReport slice not ready (report visual analysis will be skipped). {detail}";
                    await LogWarningAsync(result.Message, cancellationToken);
                    return result;
                }

                result.Success = true;
                result.Message = "ABIS healthcheck passed: toonReport slice is ready.";
                await LogInfoAsync(result.Message, cancellationToken);
                return result;
            }

            result.Message = $"ABIS bridge health check failed with status {result.StatusCode!.Value}.";
            await LogWarningAsync(result.Message, cancellationToken);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            result.Message = $"ABIS bridge health check timed out after {AutodocConstants.BridgeHttpTimeout.TotalSeconds} seconds.";
            await LogWarningAsync(result.Message, cancellationToken);
        }
        catch (Exception ex)
        {
            result.Message = $"ABIS bridge health check failed with exception: {ex.Message}";
            await LogWarningAsync(result.Message, cancellationToken);
        }

        return result;
    }

    private async Task<(bool ready, int workspaceCount, string? currentWorkspaceId, string detail)> ValidateToonReportAsync(
        CancellationToken cancellationToken)
    {
        var sliceResult = await GetSliceAsync("toonReport", cancellationToken: cancellationToken);

        if (!sliceResult.Success || sliceResult.Data == null)
        {
            var err = sliceResult.Error ?? sliceResult.Warning ?? "Unknown error retrieving toonReport slice";
            return (false, 0, null, $"Failed to retrieve toonReport slice: {err}");
        }

        try
        {
            var dataJson = sliceResult.Data.ToJsonString();
            using var doc = JsonDocument.Parse(dataJson);

            var hasContent = doc.RootElement.TryGetProperty("content", out _);
            var hasByWorkspace = doc.RootElement.TryGetProperty("byWorkspace", out var byWorkspace);
            var hasCurrentWsId = doc.RootElement.TryGetProperty("currentWorkspaceId", out var cwIdProp);

            var workspaceCount = hasByWorkspace && byWorkspace.ValueKind == JsonValueKind.Object
                ? byWorkspace.EnumerateObject().Count()
                : 0;

            var currentWorkspaceId = hasCurrentWsId ? cwIdProp.GetString() : null;
            var ready = workspaceCount > 0 && !string.IsNullOrWhiteSpace(currentWorkspaceId);

            var detail = $"Slice structure: hasContent={hasContent}, hasByWorkspace={hasByWorkspace}, " +
                         $"workspaceCount={workspaceCount}, currentWorkspaceId={currentWorkspaceId ?? "null"}";

            return (ready, workspaceCount, currentWorkspaceId, detail);
        }
        catch (Exception ex)
        {
            return (false, 0, null, $"Failed to parse toonReport slice: {ex.Message}");
        }
    }

    public virtual async Task<AbisSliceResult> GetSliceAsync(
        string sliceName,
        string? format = null,
        TokenAccumulationService? tokenAccumulator = null,
        CancellationToken cancellationToken = default)
    {
        var result = new AbisSliceResult { SliceName = sliceName };
        var payloadObject = new { sliceName, format };
        var payload = JsonSerializer.Serialize(payloadObject, _serializerOptions);
        var delay = AutodocConstants.InitialRetryDelay;

        for (var attempt = 1; attempt <= AutodocConstants.MaxRetryAttempts; attempt++)
        {
            try
            {
                await LogInfoAsync($"Requesting slice '{sliceName}' (attempt {attempt}/{AutodocConstants.MaxRetryAttempts})...", cancellationToken);

                using var content = new StringContent(payload, Encoding.UTF8);
                content.Headers.ContentType = new MediaTypeHeaderValue(MediaTypeNames.Application.Json);
                var response = await _httpClient.PostAsync(AutodocConstants.BridgeSliceGetEndpoint, content, cancellationToken);
                result.StatusCode = (int)response.StatusCode;

                var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
                var root = ParseJsonSafe(responseText);
                var dataNode = ExtractDataNode(root);

                var success = GetBoolean(root, "success") ?? response.IsSuccessStatusCode;
                var locked = IsLocked(response.StatusCode, dataNode);

                result.Locked = locked;
                result.Data = dataNode;

                if (success && dataNode != null)
                {
                    result.Success = true;
                    try
                    {
                        var charCount = dataNode.ToJsonString().Length;
                        tokenAccumulator?.RecordSlice(sliceName, charCount, "Prerequisite Validation", 0);
                    }
                    catch (Exception ex)
                    {
                        await LogWarningAsync($"Token tracking failed for slice '{sliceName}': {ex.Message}", cancellationToken);
                    }
                    
                    await LogInfoAsync($"Slice '{sliceName}' retrieved.", cancellationToken);
                    return result;
                }

                var message = GetString(root, "error") ?? GetString(root, "message");
                result.Error = message;
                result.Warning = locked
                    ? $"Slice '{sliceName}' is locked or too large; skipping."
                    : message ?? $"Slice '{sliceName}' unavailable (status {result.StatusCode}).";

                // Stop retrying on locked slices or non-retriable status codes
                if (locked || !ShouldRetry(response.StatusCode) || attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Warning, cancellationToken);
                    return result;
                }
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                result.Warning = $"Slice '{sliceName}' request timed out after {AutodocConstants.BridgeHttpTimeout.TotalSeconds} seconds.";
                if (attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Warning, cancellationToken);
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.Error = $"Exception requesting slice '{sliceName}': {ex.Message}";
                if (attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Error, cancellationToken);
                    return result;
                }
            }

            await Task.Delay(delay, cancellationToken);
            delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * 2);
        }

        return result;
    }

    public virtual async Task<AbisGraphQueryResult> QueryGraphAsync(
        AbisGraphQueryRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.WorkspaceId))
            throw new ArgumentException("workspaceId is required for graph query.", nameof(request.WorkspaceId));
        if (string.IsNullOrWhiteSpace(request.EntityType))
            throw new ArgumentException("entityType is required for graph query.", nameof(request.EntityType));
        if (request.EntityType.Equals("node", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(request.NodeType) &&
            string.IsNullOrWhiteSpace(request.StandardizedType))
        {
            throw new ArgumentException(
                "nodeType or standardizedType is required when entityType is 'node'.",
                nameof(request.NodeType));
        }
        if (request.EntityType.Equals("edge", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(request.EdgeType))
        {
            throw new ArgumentException("edgeType is required when entityType is 'edge'.", nameof(request.EdgeType));
        }
        if (request.Limit.HasValue && request.Limit <= 0)
            throw new ArgumentException("limit must be greater than 0 when provided.", nameof(request.Limit));
        if (request.Offset.HasValue && request.Offset < 0)
            throw new ArgumentException("offset must be 0 or greater when provided.", nameof(request.Offset));

        return await ExecuteGraphRequestAsync(
            AutodocConstants.BridgeGraphQueryEndpoint,
            request,
            cancellationToken);
    }

    public virtual async Task<AbisGraphLineageResult> GetGraphLineageAsync(
        AbisGraphLineageRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.WorkspaceId))
            throw new ArgumentException("workspaceId is required for graph lineage.", nameof(request.WorkspaceId));
        if (string.IsNullOrWhiteSpace(request.NodeId))
            throw new ArgumentException("nodeId is required for graph lineage.", nameof(request.NodeId));
        if (string.IsNullOrWhiteSpace(request.Direction))
            throw new ArgumentException("direction is required for graph lineage.", nameof(request.Direction));

        return await ExecuteGraphLineageRequestAsync(
            AutodocConstants.BridgeGraphLineageEndpoint,
            request,
            cancellationToken);
    }

    /// <summary>
    /// Resolves a batch of (nodeType, name[, tableName]) specs to ABIS graph node IDs
    /// in a single HTTP call. Use this instead of calling QueryGraphAsync per entity to
    /// avoid the 30-second per-call timeout that compounds over N tables/columns.
    /// </summary>
    public virtual async Task<AbisResolveNodesBulkResult> ResolveNodesBulkAsync(
        string workspaceId,
        string? graphId,
        IReadOnlyList<AbisNodeResolveSpec> specs,
        CancellationToken cancellationToken = default)
    {
        if (specs == null || specs.Count == 0)
            return new AbisResolveNodesBulkResult { Success = true, Resolved = Array.Empty<AbisResolvedNode>() };

        var payload = JsonSerializer.Serialize(new
        {
            workspaceId,
            graphId,
            nodes = specs.Select(s => new { s.StandardizedType, s.Label }).ToArray(),
        }, _serializerOptions);

        var result = new AbisResolveNodesBulkResult();

        try
        {
            using var content = new StringContent(payload, Encoding.UTF8);
            content.Headers.ContentType = new MediaTypeHeaderValue(MediaTypeNames.Application.Json);
            var response = await _httpClient.PostAsync(
                AutodocConstants.BridgeGraphResolveNodesBulkEndpoint, content, cancellationToken);

            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(responseText);
            var root = doc.RootElement;

            result.Success = root.TryGetProperty("success", out var s) && s.GetBoolean();

            if (root.TryGetProperty("resolved", out var resolvedArr) && resolvedArr.ValueKind == JsonValueKind.Array)
            {
                result.Resolved = resolvedArr.EnumerateArray().Select(el =>
                {
                    el.TryGetProperty("nodeId", out var idProp);
                    el.TryGetProperty("standardizedType", out var typeProp);
                    el.TryGetProperty("label", out var labelProp);
                    return new AbisResolvedNode
                    {
                        StandardizedType = typeProp.ValueKind == JsonValueKind.String ? typeProp.GetString()! : string.Empty,
                        Label = labelProp.ValueKind == JsonValueKind.String ? labelProp.GetString()! : string.Empty,
                        NodeId = idProp.ValueKind == JsonValueKind.String ? idProp.GetString() : null,
                    };
                }).ToArray();
            }
            else
            {
                result.Resolved = Array.Empty<AbisResolvedNode>();
            }

            if (!result.Success && root.TryGetProperty("error", out var errProp))
                result.Error = errProp.GetString();
        }
        catch (Exception ex)
        {
            result.Error = $"resolve-nodes-bulk failed: {ex.Message}";
        }

        return result;
    }

    public virtual async Task<AbisGraphQueryResult> EnrichGraphNodesWriteAsync(
        AbisGraphEnrichRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        if (string.IsNullOrWhiteSpace(request.WorkspaceId))
            throw new ArgumentException("workspaceId is required for graph enrich.", nameof(request.WorkspaceId));
        if (string.IsNullOrWhiteSpace(request.Operation))
            throw new ArgumentException("operation is required for graph enrich.", nameof(request.Operation));
        if (!request.Operation.Equals("write", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Only 'write' is permitted via EnrichGraphNodesWriteAsync.", nameof(request.Operation));
        if (request.Enrichments == null || request.Enrichments.Count == 0)
            throw new ArgumentException("enrichments are required when operation is 'write'.", nameof(request.Enrichments));

        return await ExecuteGraphEnrichRequestAsync(
            AutodocConstants.BridgeGraphEnrichNodesEndpoint,
            request,
            cancellationToken);
    }

    private static JsonNode? ParseJsonSafe(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        try
        {
            return JsonNode.Parse(text);
        }
        catch
        {
            return null;
        }
    }

    private static JsonNode? ExtractDataNode(JsonNode? root)
    {
        if (root == null)
            return null;

        if (root["data"] != null)
            return root["data"];

        return root;
    }

    private static bool? GetBoolean(JsonNode? node, string propertyName)
    {
        if (node == null)
            return null;

        if (node[propertyName] is JsonValue value &&
            value.TryGetValue<bool>(out var boolValue))
        {
            return boolValue;
        }

        return null;
    }

    private static string? GetString(JsonNode? node, string propertyName)
    {
        if (node == null)
            return null;

        if (node[propertyName] is JsonValue value &&
            value.TryGetValue<string>(out var stringValue))
        {
            return stringValue;
        }

        return null;
    }

    private static bool IsLocked(HttpStatusCode statusCode, JsonNode? dataNode)
    {
        if (statusCode == HttpStatusCode.Locked)
            return true;

        var disabledByTokenLimit = GetBoolean(dataNode, "disabledByTokenLimit") ?? false;
        var statusText = GetString(dataNode, "status") ?? GetString(dataNode, "state");
        var isStatusLocked = statusText != null &&
            statusText.Contains("locked", StringComparison.OrdinalIgnoreCase);

        return disabledByTokenLimit || isStatusLocked;
    }

    private static bool ShouldRetry(HttpStatusCode statusCode)
    {
        return statusCode == HttpStatusCode.RequestTimeout ||
               statusCode == HttpStatusCode.TooManyRequests ||
               statusCode == HttpStatusCode.ServiceUnavailable;
    }

    private async Task<AbisGraphQueryResult> ExecuteGraphRequestAsync(
        string endpoint,
        AbisGraphQueryRequest request,
        CancellationToken cancellationToken)
    {
        var result = new AbisGraphQueryResult();
        var payload = JsonSerializer.Serialize(request, _serializerOptions);
        var delay = AutodocConstants.InitialRetryDelay;

        for (var attempt = 1; attempt <= AutodocConstants.MaxRetryAttempts; attempt++)
        {
            try
            {
                await LogInfoAsync($"Requesting graph query (attempt {attempt}/{AutodocConstants.MaxRetryAttempts})...", cancellationToken);
                using var content = new StringContent(payload, Encoding.UTF8);
                content.Headers.ContentType = new MediaTypeHeaderValue(MediaTypeNames.Application.Json);
                var response = await _httpClient.PostAsync(endpoint, content, cancellationToken);
                result.StatusCode = (int)response.StatusCode;

                var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
                var root = ParseJsonSafe(responseText);
                var dataNode = ExtractDataNode(root);

                var success = GetBoolean(root, "success") ?? response.IsSuccessStatusCode;
                result.Data = dataNode;

                if (success && dataNode != null)
                {
                    result.Success = true;
                    await LogInfoAsync("Graph query succeeded.", cancellationToken);
                    return result;
                }

                var message = GetString(root, "error") ?? GetString(root, "message");
                result.Error = message ?? $"Graph query failed (status {result.StatusCode}).";

                if (!ShouldRetry(response.StatusCode) || attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Error, cancellationToken);
                    return result;
                }
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                result.Warning = $"Graph query timed out after {AutodocConstants.BridgeHttpTimeout.TotalSeconds} seconds.";
                if (attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Warning, cancellationToken);
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.Error = $"Exception during graph query: {ex.Message}";
                if (attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Error, cancellationToken);
                    return result;
                }
            }

            await Task.Delay(delay, cancellationToken);
            delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * 2);
        }

        return result;
    }

    private async Task<AbisGraphLineageResult> ExecuteGraphLineageRequestAsync(
        string endpoint,
        AbisGraphLineageRequest request,
        CancellationToken cancellationToken)
    {
        var result = new AbisGraphLineageResult();
        var payload = JsonSerializer.Serialize(request, _serializerOptions);
        var delay = AutodocConstants.InitialRetryDelay;

        for (var attempt = 1; attempt <= AutodocConstants.MaxRetryAttempts; attempt++)
        {
            try
            {
                await LogInfoAsync($"Requesting graph lineage (attempt {attempt}/{AutodocConstants.MaxRetryAttempts})...", cancellationToken);
                using var content = new StringContent(payload, Encoding.UTF8);
                content.Headers.ContentType = new MediaTypeHeaderValue(MediaTypeNames.Application.Json);
                var response = await _httpClient.PostAsync(endpoint, content, cancellationToken);
                result.StatusCode = (int)response.StatusCode;

                var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
                var root = ParseJsonSafe(responseText);
                var dataNode = ExtractDataNode(root);

                var success = GetBoolean(root, "success") ?? response.IsSuccessStatusCode;
                result.Data = dataNode;

                if (success && dataNode != null)
                {
                    result.Success = true;
                    await LogInfoAsync("Graph lineage query succeeded.", cancellationToken);
                    return result;
                }

                var message = GetString(root, "error") ?? GetString(root, "message");
                result.Error = message ?? $"Graph lineage query failed (status {result.StatusCode}).";

                if (!ShouldRetry(response.StatusCode) || attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Error, cancellationToken);
                    return result;
                }
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                result.Warning = $"Graph lineage timed out after {AutodocConstants.BridgeHttpTimeout.TotalSeconds} seconds.";
                if (attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Warning, cancellationToken);
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.Error = $"Exception during graph lineage query: {ex.Message}";
                if (attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Error, cancellationToken);
                    return result;
                }
            }

            await Task.Delay(delay, cancellationToken);
            delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * 2);
        }

        return result;
    }

    private async Task<AbisGraphQueryResult> ExecuteGraphEnrichRequestAsync(
        string endpoint,
        AbisGraphEnrichRequest request,
        CancellationToken cancellationToken)
    {
        var result = new AbisGraphQueryResult();
        var payload = JsonSerializer.Serialize(request, _serializerOptions);
        var delay = AutodocConstants.InitialRetryDelay;

        for (var attempt = 1; attempt <= AutodocConstants.MaxRetryAttempts; attempt++)
        {
            try
            {
                await LogInfoAsync($"Requesting graph enrich-nodes (attempt {attempt}/{AutodocConstants.MaxRetryAttempts})...", cancellationToken);
                using var content = new StringContent(payload, Encoding.UTF8);
                content.Headers.ContentType = new MediaTypeHeaderValue(MediaTypeNames.Application.Json);
                var response = await _httpClient.PostAsync(endpoint, content, cancellationToken);
                result.StatusCode = (int)response.StatusCode;

                var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
                var root = ParseJsonSafe(responseText);
                var dataNode = ExtractDataNode(root);

                var success = GetBoolean(root, "success") ?? response.IsSuccessStatusCode;
                result.Data = dataNode;

                if (success && dataNode != null)
                {
                    result.Success = true;
                    await LogInfoAsync("Graph enrich-nodes request succeeded.", cancellationToken);
                    return result;
                }

                var message = GetString(root, "error") ?? GetString(root, "message");
                result.Error = message ?? $"Graph enrich-nodes request failed (status {result.StatusCode}).";

                if (!ShouldRetry(response.StatusCode) || attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Error, cancellationToken);
                    return result;
                }
            }
            catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                result.Warning = $"Graph enrich-nodes timed out after {AutodocConstants.BridgeHttpTimeout.TotalSeconds} seconds.";
                if (attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Warning, cancellationToken);
                    return result;
                }
            }
            catch (Exception ex)
            {
                result.Error = $"Exception during graph enrich-nodes request: {ex.Message}";
                if (attempt == AutodocConstants.MaxRetryAttempts)
                {
                    await LogWarningAsync(result.Error, cancellationToken);
                    return result;
                }
            }

            await Task.Delay(delay, cancellationToken);
            delay = TimeSpan.FromMilliseconds(delay.TotalMilliseconds * 2);
        }

        return result;
    }

    private Task LogInfoAsync(string? message, CancellationToken cancellationToken)
    {
        _logger?.LogInformation("{Message}", message);
        return _fileLogger?.LogInfoAsync(message ?? string.Empty, cancellationToken) ?? Task.CompletedTask;
    }

    private Task LogWarningAsync(string? message, CancellationToken cancellationToken)
    {
        _logger?.LogWarning("{Message}", message);
        return _fileLogger?.LogWarningAsync(message ?? string.Empty, cancellationToken) ?? Task.CompletedTask;
    }
}

