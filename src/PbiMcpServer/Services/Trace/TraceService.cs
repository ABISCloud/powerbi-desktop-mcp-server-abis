using System.Collections.Concurrent;
using PbiMcpServer.Services.Write;

namespace PbiMcpServer.Services.Trace;

public class TraceService
{
    private readonly IModelOperations _modelOperations;
    private object? _trace;
    private string? _traceName;
    private readonly ConcurrentQueue<Dictionary<string, object?>> _events = new();

    public TraceService(IModelOperations modelOperations)
    {
        _modelOperations = modelOperations;
    }

    public void Start(IEnumerable<string>? eventNames = null)
    {
        if (_trace != null)
            throw new InvalidOperationException("Trace already running");

        var server = _modelOperations.GetServer();
        var traceType = AppDomain.CurrentDomain
            .GetAssemblies()
            .Select(a => a.GetType("Microsoft.AnalysisServices.Trace", false))
            .FirstOrDefault(t => t != null);
        if (traceType == null)
            // Confirmed (2026-07-05, see MCP_LIVE_MODEL_AUDIT.md finding L2): the classic AMO
            // Microsoft.AnalysisServices.Trace type does not exist at all in the .NET-Core-compatible
            // Microsoft.AnalysisServices.NetCore.retail.amd64 package this project depends on -- it was
            // never ported for cross-platform use. This is a permanent platform limitation, not a
            // transient connectivity issue: retrying or reconnecting will not help.
            throw new InvalidOperationException(
                "Trace capture is not available: the classic AMO Trace API (Microsoft.AnalysisServices.Trace) " +
                "is not present in the .NET-Core Analysis Services client library this server uses, so server-side " +
                "trace capture cannot work on this platform. This is a permanent limitation, not a connection problem " +
                "-- reconnecting will not help. Use Power BI Desktop's own Performance Analyzer, or run trace capture " +
                "from a separate tool built against the full .NET Framework AMO client if you need XMLA-level trace events.");

        _trace = Activator.CreateInstance(traceType) ?? throw new InvalidOperationException("Failed to create Trace instance.");
        _traceName = $"PbiMcpTrace_{DateTime.UtcNow:yyyyMMdd_HHmmss}";
        traceType.GetProperty("Name")?.SetValue(_trace, _traceName);

        var tracesProperty = server.GetType().GetProperty("Traces")
            ?? throw new InvalidOperationException("Server trace collection is not available.");
        var traces = tracesProperty.GetValue(server) ?? throw new InvalidOperationException("Server trace collection is null.");
        traces.GetType().GetMethod("Add")?.Invoke(traces, new[] { _trace });
        traceType.GetMethod("Start")?.Invoke(_trace, null);
    }

    public void Stop()
    {
        if (_trace == null)
            return;

        var traceType = _trace.GetType();
        traceType.GetMethod("Stop")?.Invoke(_trace, null);
        var server = _modelOperations.GetServer();
        var tracesProperty = server.GetType().GetProperty("Traces");
        var traces = tracesProperty?.GetValue(server);
        if (traces != null && !string.IsNullOrWhiteSpace(_traceName))
        {
            traces.GetType().GetMethod("Remove", new[] { typeof(string) })?.Invoke(traces, new object[] { _traceName });
        }
        _trace = null;
        _traceName = null;
    }

    public bool IsRunning => _trace != null;

    public List<Dictionary<string, object?>> Fetch(bool clear = false)
    {
        var snapshot = _events.ToList();
        if (clear)
        {
            while (_events.TryDequeue(out _))
            {
            }
        }
        return snapshot;
    }
}
