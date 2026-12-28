using System.Text;
using System.Text.Json;
using PbiMcpServer.Capabilities.Export;
using PbiMcpServer.Infrastructure.Logging;
using PbiMcpServer.Services.Trace;

namespace PbiMcpServer.Capabilities.Trace;

public class ModelTraceStart : IMcpCapability
{
    private readonly TraceService _traceService;
    public string Name => "model.traceStart";

    public ModelTraceStart(TraceService traceService, FileLogger? logger = null)
    {
        _traceService = traceService;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var events = new List<string>();
        if (parameters?.TryGetProperty("events", out var eventsElement) == true &&
            eventsElement.ValueKind == JsonValueKind.Array)
        {
            events.AddRange(eventsElement.EnumerateArray()
                .Select(x => x.GetString())
                .Where(x => !string.IsNullOrWhiteSpace(x))!
                .Cast<string>());
        }

        _traceService.Start(events);
        return Task.FromResult<object?>(new { success = true, message = "Trace started" });
    }
}

public class ModelTraceStop : IMcpCapability
{
    private readonly TraceService _traceService;
    public string Name => "model.traceStop";

    public ModelTraceStop(TraceService traceService, FileLogger? logger = null)
    {
        _traceService = traceService;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        _traceService.Stop();
        return Task.FromResult<object?>(new { success = true, message = "Trace stopped" });
    }
}

public class ModelTraceFetch : IMcpCapability
{
    private readonly TraceService _traceService;
    public string Name => "model.traceFetch";

    public ModelTraceFetch(TraceService traceService, FileLogger? logger = null)
    {
        _traceService = traceService;
    }

    public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var clear = parameters?.TryGetProperty("clear", out var clearElement) == true &&
                    clearElement.ValueKind == JsonValueKind.True;
        var rows = _traceService.Fetch(clear);
        return Task.FromResult<object?>(new { success = true, count = rows.Count, rows });
    }
}

public class ModelTraceExport : IMcpCapability
{
    private readonly TraceService _traceService;
    public string Name => "model.traceExport";

    public ModelTraceExport(TraceService traceService, FileLogger? logger = null)
    {
        _traceService = traceService;
    }

    public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
    {
        var filePath = parameters?.TryGetProperty("filePath", out var fileElement) == true
            ? fileElement.GetString()
            : null;
        var exportPath = ExportPathHelper.EnsureDefaultPath(filePath, $"trace-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
        var rows = _traceService.Fetch(false);
        var json = JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(exportPath, json, Encoding.UTF8, cancellationToken);
        return new { success = true, filePath = exportPath, count = rows.Count };
    }
}
