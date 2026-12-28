using System.Net.Http.Json;
using System.Text.Json;

namespace PbiMcpServer.Services.Crystal;

public sealed class CrystalSidecarException : Exception
{
    public CrystalSidecarException(string errorCode, string message) : base(message)
    {
        ErrorCode = errorCode;
    }

    public string ErrorCode { get; }
}

public sealed class CrystalSidecarClient
{
    private readonly HttpClient _httpClient;

    public CrystalSidecarClient(HttpClient httpClient)
    {
        _httpClient = httpClient;
    }

    public async Task<JsonElement> InspectAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath))
            throw new InvalidOperationException("filePath is required.");

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.PostAsJsonAsync("/crystal/inspect", new { filePath }, cancellationToken);
        }
        catch (Exception ex)
        {
            throw new CrystalSidecarException("SIDECAR_UNREACHABLE", $"Crystal sidecar is unreachable: {ex.Message}");
        }

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var parsed = TryParseError(body);
            var code = parsed.errorCode ?? "RPT_UNKNOWN";
            var message = parsed.message ?? $"Crystal sidecar returned HTTP {(int)response.StatusCode}.";
            throw new CrystalSidecarException(code, message);
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body);
        }
        catch (Exception ex)
        {
            throw new CrystalSidecarException("RPT_UNKNOWN", $"Crystal sidecar returned non-JSON response: {ex.Message}");
        }

        return doc.RootElement.Clone();
    }

    private static (string? errorCode, string? message) TryParseError(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            string? errorCode = null;
            string? message = null;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("errorCode", out var ec) && ec.ValueKind == JsonValueKind.String)
                    errorCode = ec.GetString();
                if (root.TryGetProperty("message", out var msg) && msg.ValueKind == JsonValueKind.String)
                    message = msg.GetString();
            }

            return (errorCode, message);
        }
        catch
        {
            return (null, null);
        }
    }
}
