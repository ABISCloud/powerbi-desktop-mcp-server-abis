using System.Text.Json;
using Moq;
using PbiMcpServer.Bootstrap;
using PbiMcpServer.Capabilities;
using PbiMcpServer.Contracts;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.V2;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Bootstrap;

/// <summary>
/// The host decides two things per capability: whether it runs behind the TOM lock, and whether a
/// model must be connected first. Both default to "yes"; a capability opts out with
/// <see cref="IModelIndependentCapability"/>.
///
/// Regression: the lock used to be granted by a "model." name prefix, so pbi.read and the
/// pbi.write* tools ran unlocked, and pbi.connect was blocked by the connection check it is meant to fix.
/// </summary>
public class McpServerHostModelLockTests
{
    /// <summary>Records how many handlers are inside HandleAsync at the same time.</summary>
    private sealed class ConcurrencyProbe
    {
        private int _active;
        private int _max;
        private int _calls;

        public int MaxConcurrent => _max;
        public int Calls => _calls;

        public async Task<object?> RunAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _calls);
            var now = Interlocked.Increment(ref _active);
            int seen;
            while (now > (seen = Volatile.Read(ref _max)))
                Interlocked.CompareExchange(ref _max, now, seen);

            try
            {
                await Task.Delay(100, cancellationToken);
                return new { ok = true };
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }
    }

    private sealed class ModelBoundCapability : IMcpCapability
    {
        private readonly ConcurrencyProbe _probe;
        public ModelBoundCapability(string name, ConcurrencyProbe probe) { Name = name; _probe = probe; }
        public string Name { get; }
        public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
            => _probe.RunAsync(cancellationToken);
    }

    /// <summary>Completes only when two calls are inside the handler at once.</summary>
    private abstract class PeerWaitingCapability : IMcpCapability
    {
        private readonly TaskCompletionSource _bothInside = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _inside;
        private int _calls;

        protected PeerWaitingCapability(string name) { Name = name; }
        public string Name { get; }
        public int Calls => _calls;
        public int WaitForPeers { get; init; } = 2;
        public bool SawAllPeersInside => _bothInside.Task.IsCompletedSuccessfully;

        public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _calls);
            try
            {
                if (Interlocked.Increment(ref _inside) >= WaitForPeers)
                    _bothInside.TrySetResult();

                await _bothInside.Task.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
                return new { ok = true };
            }
            finally
            {
                Interlocked.Decrement(ref _inside);
            }
        }
    }

    private sealed class FileOnlyCapability : PeerWaitingCapability, IModelIndependentCapability
    {
        public FileOnlyCapability(string name) : base(name) { }
    }

    /// <summary>Carries no marker: whether it runs behind the lock depends on its name alone.</summary>
    private sealed class UnmarkedCapability : PeerWaitingCapability
    {
        public UnmarkedCapability(string name) : base(name) { }
    }

    /// <summary>Fails on every call, either before its first await or after it.</summary>
    private sealed class FailingCapability : IMcpCapability
    {
        private readonly bool _throwsBeforeFirstAwait;

        public FailingCapability(string name, bool throwsBeforeFirstAwait)
        {
            Name = name;
            _throwsBeforeFirstAwait = throwsBeforeFirstAwait;
        }

        public string Name { get; }

        public Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
        {
            if (_throwsBeforeFirstAwait)
                throw new InvalidOperationException("model save failed");

            return FailLaterAsync();
        }

        private static async Task<object?> FailLaterAsync()
        {
            await Task.Yield();
            throw new InvalidOperationException("model save failed");
        }
    }

    /// <summary>
    /// Does not react to cancellation until released, like a synchronous TOM call that hangs inside
    /// Analysis Services.
    /// </summary>
    private sealed class StuckCapability : IMcpCapability
    {
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public StuckCapability(string name) { Name = name; }
        public string Name { get; }
        public void Release() => _release.TrySetResult();

        public async Task<object?> HandleAsync(JsonElement? parameters, CancellationToken cancellationToken = default)
        {
            await _release.Task;
            return new { ok = true };
        }
    }

    private static string ResultJson(McpResponse response) => JsonSerializer.Serialize(response.Result);

    /// <summary>A failing tool answers with isError inside the result, not with a JSON-RPC error.</summary>
    private static void AssertToolFailed(McpResponse response, string expectedText)
    {
        var json = ResultJson(response);
        Assert.Contains("\"isError\":true", json);
        Assert.Contains(expectedText, json);
    }

    private static void AssertToolSucceeded(McpResponse response)
    {
        Assert.Null(response.Error);
        Assert.DoesNotContain("\"isError\":true", ResultJson(response));
    }

    private static McpServerHost CreateHost(TomConnectionManager? connectionManager = null) =>
        new(new StringReader(""), new StringWriter(), logger: null, connectionManager: connectionManager);

    private static Task<McpResponse> CallTool(McpServerHost host, string toolName, int id = 1) =>
        host.HandleHttpRequestAsync(new McpRequest
        {
            JsonRpc = "2.0",
            Id = id,
            Method = "tools/call",
            Params = JsonDocument.Parse($@"{{""name"":""{toolName}"",""arguments"":{{}}}}").RootElement
        }, CancellationToken.None);

    private static Task<McpResponse> CallMethod(McpServerHost host, string method, int id = 1) =>
        host.HandleHttpRequestAsync(new McpRequest
        {
            JsonRpc = "2.0",
            Id = id,
            Method = method,
            Params = JsonDocument.Parse("{}").RootElement
        }, CancellationToken.None);

    private static TomConnectionManager DisconnectedConnectionManager()
    {
        var connectionManager = new Mock<TomConnectionManager>(MockBehavior.Loose);
        connectionManager.Setup(m => m.TestConnection()).Returns(false);
        return connectionManager.Object;
    }

    // ── TOM lock ──────────────────────────────────────────────────────────────

    [Theory(Timeout = 10000)]
    [InlineData("pbi_read", "pbi.read")]
    [InlineData("pbi_write_measure", "pbi.writeMeasure")]
    [InlineData("pbi_write_table", "pbi.writeTable")]
    [InlineData("pbi_write_relationship", "pbi.writeRelationship")]
    [InlineData("run_dax", "model.runDax")]
    public async Task ModelBoundTool_CalledInParallel_RunsOneAtATime(string toolName, string capabilityName)
    {
        var probe = new ConcurrencyProbe();
        var host = CreateHost();
        host.RegisterCapability(new ModelBoundCapability(capabilityName, probe));

        var responses = await Task.WhenAll(
            CallTool(host, toolName, 1), CallTool(host, toolName, 2), CallTool(host, toolName, 3));

        Assert.All(responses, r => Assert.Null(r.Error));
        Assert.Equal(3, probe.Calls);
        Assert.Equal(1, probe.MaxConcurrent);
    }

    [Fact(Timeout = 10000)]
    public async Task DifferentModelBoundTools_ShareOneLock()
    {
        var probe = new ConcurrencyProbe();
        var host = CreateHost();
        host.RegisterCapability(new ModelBoundCapability("pbi.read", probe));
        host.RegisterCapability(new ModelBoundCapability("pbi.writeMeasure", probe));
        host.RegisterCapability(new ModelBoundCapability("model.runDax", probe));

        var responses = await Task.WhenAll(
            CallTool(host, "pbi_read", 1), CallTool(host, "pbi_write_measure", 2), CallTool(host, "run_dax", 3));

        Assert.All(responses, r => Assert.Null(r.Error));
        Assert.Equal(1, probe.MaxConcurrent);
    }

    [Fact(Timeout = 10000)]
    public async Task DirectMethodCall_TakesTheSameLockAsToolsCall()
    {
        var probe = new ConcurrencyProbe();
        var host = CreateHost();
        host.RegisterCapability(new ModelBoundCapability("pbi.read", probe));

        var responses = await Task.WhenAll(
            CallMethod(host, "pbi.read", 1), CallTool(host, "pbi_read", 2), CallMethod(host, "pbi.read", 3));

        Assert.All(responses, r => Assert.Null(r.Error));
        Assert.Equal(3, probe.Calls);
        Assert.Equal(1, probe.MaxConcurrent);
    }

    [Fact(Timeout = 10000)]
    public async Task ModelIndependentTool_CalledInParallel_IsNotSerialized()
    {
        // The handler waits until two calls are inside it at once. Behind the lock the second call
        // could not enter while the first is waiting, so the first would give up after its timeout.
        var fileOnly = new FileOnlyCapability("model.themeValidate");
        var host = CreateHost();
        host.RegisterCapability(fileOnly);

        await Task.WhenAll(CallTool(host, "theme_validate", 1), CallTool(host, "theme_validate", 2));

        Assert.Equal(2, fileOnly.Calls);
        Assert.True(fileOnly.SawAllPeersInside, "Both calls should have been inside the handler at the same time.");
    }

    [Theory(Timeout = 10000)]
    [InlineData("abis.listWorkspaces", false)] // bridge capability: exempt by its name
    [InlineData("graph.infer", true)]          // file-only capability: exempt by its marker
    public async Task CapabilityThatDoesNotUseTheModel_CalledDirectlyInParallel_IsNotSerialized(string name, bool marked)
    {
        PeerWaitingCapability capability = marked ? new FileOnlyCapability(name) : new UnmarkedCapability(name);
        var host = CreateHost();
        host.RegisterCapability(capability);

        var responses = await Task.WhenAll(CallMethod(host, name, 1), CallMethod(host, name, 2));

        Assert.All(responses, r => Assert.Null(r.Error));
        Assert.True(capability.SawAllPeersInside, "Both calls should have been inside the handler at the same time.");
    }

    // ── The lock is always given back ─────────────────────────────────────────

    [Theory(Timeout = 10000)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ModelBoundTool_ThatFails_GivesTheLockBack(bool throwsBeforeFirstAwait)
    {
        var probe = new ConcurrencyProbe();
        var host = CreateHost();
        host.ToolTimeoutOverride = TimeSpan.FromSeconds(3);
        host.RegisterCapability(new FailingCapability("pbi.writeMeasure", throwsBeforeFirstAwait));
        host.RegisterCapability(new ModelBoundCapability("pbi.read", probe));

        AssertToolFailed(await CallTool(host, "pbi_write_measure", 1), "model save failed");
        var failedDirectCall = await CallMethod(host, "pbi.writeMeasure", 2);
        Assert.Contains("model save failed", failedDirectCall.Error?.Message);

        // A lock that was not given back would make these two wait until they time out.
        AssertToolSucceeded(await CallTool(host, "pbi_read", 3));
        Assert.Null((await CallMethod(host, "pbi.read", 4)).Error);
        Assert.Equal(2, probe.Calls);
    }

    [Fact(Timeout = 20000)]
    public async Task ToolThatOutlivesItsTimeout_KeepsTheLock_UntilItReallyFinishes()
    {
        var stuck = new StuckCapability("pbi.writeMeasure");
        var probe = new ConcurrencyProbe();
        var host = CreateHost();
        host.ToolTimeoutOverride = TimeSpan.FromMilliseconds(300);
        host.RegisterCapability(stuck);
        host.RegisterCapability(new ModelBoundCapability("pbi.read", probe));

        // The caller gets its timeout, but the operation is still running against the model.
        AssertToolFailed(await CallTool(host, "pbi_write_measure", 1), "exceeded timeout");

        // So nothing else may touch the model yet. Both ways of calling give up with a clear
        // message instead of running next to the stuck operation or waiting forever.
        AssertToolFailed(await CallTool(host, "pbi_read", 2), "could not start within");
        var directCall = await CallMethod(host, "pbi.read", 3);
        Assert.Contains("could not start within", directCall.Error?.Message);
        Assert.Equal(0, probe.Calls);

        // Once the stuck operation ends, the model is available again, to one caller at a time.
        stuck.Release();
        host.ToolTimeoutOverride = TimeSpan.FromSeconds(5);

        var responses = await Task.WhenAll(
            CallTool(host, "pbi_read", 4), CallTool(host, "pbi_read", 5), CallMethod(host, "pbi.read", 6));

        AssertToolSucceeded(responses[0]);
        AssertToolSucceeded(responses[1]);
        Assert.Null(responses[2].Error);
        Assert.Equal(3, probe.Calls);
        Assert.Equal(1, probe.MaxConcurrent);
    }

    // ── Connection pre-check ──────────────────────────────────────────────────

    [Fact(Timeout = 10000)]
    public async Task PbiConnect_RunsWhenNothingIsConnected()
    {
        var probe = new ConcurrencyProbe();
        var host = CreateHost(DisconnectedConnectionManager());
        host.RegisterCapability(new ModelBoundCapability("pbi.connect", probe));

        var response = await CallTool(host, "pbi_connect");

        Assert.Null(response.Error);
        Assert.Equal(1, probe.Calls);
    }

    [Fact(Timeout = 10000)]
    public async Task ModelIndependentTool_RunsWhenNothingIsConnected()
    {
        var fileOnly = new FileOnlyCapability("model.themeValidate") { WaitForPeers = 1 };
        var host = CreateHost(DisconnectedConnectionManager());
        host.RegisterCapability(fileOnly);

        var response = await CallTool(host, "theme_validate");

        Assert.Null(response.Error);
        Assert.Equal(1, fileOnly.Calls);
    }

    [Fact(Timeout = 10000)]
    public async Task ModelBoundTool_StillNeedsAConnection()
    {
        var probe = new ConcurrencyProbe();
        var host = CreateHost(DisconnectedConnectionManager());
        host.RegisterCapability(new ModelBoundCapability("pbi.read", probe));

        var response = await CallTool(host, "pbi_read");

        Assert.NotNull(response.Error);
        Assert.Equal(0, probe.Calls);
    }

    // ── The real file-only tools carry the marker ─────────────────────────────

    [Theory]
    [InlineData(typeof(PbiMcpServer.Capabilities.Reporting.Theme.ModelThemeValidate))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Reporting.ReportJsonCapability))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Reporting.ReportDecodeCapability))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Reporting.ModelAnalyzeReport))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Reporting.ReportPbirToLegacyCapability))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Export.ModelTmdlToBim))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Reporting.Write.ReportRollback))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Graph.GraphInfer))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Graph.GraphInferHints))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Graph.GraphQueryLineage))]
    public void FileOnlyCapability_IsMarkedModelIndependent(Type capabilityType)
    {
        Assert.True(typeof(IModelIndependentCapability).IsAssignableFrom(capabilityType));
    }

    [Theory]
    [InlineData(typeof(PbiMcpServer.Capabilities.V2.PbiConnect))]
    [InlineData(typeof(PbiMcpServer.Capabilities.V2.PbiRead))]
    [InlineData(typeof(PbiMcpServer.Capabilities.V2.PbiWriteTable))]
    [InlineData(typeof(PbiMcpServer.Capabilities.V2.PbiWriteMeasure))]
    [InlineData(typeof(PbiMcpServer.Capabilities.V2.PbiWriteRelationship))]
    [InlineData(typeof(PbiMcpServer.Capabilities.Reporting.Write.ReportWritePage))]
    public void ModelBoundCapability_IsNotMarkedModelIndependent(Type capabilityType)
    {
        Assert.False(typeof(IModelIndependentCapability).IsAssignableFrom(capabilityType));
    }

    private static Type[] CapabilitiesThatOptOut()
    {
        Type?[] types;
        try
        {
            types = typeof(IMcpCapability).Assembly.GetTypes();
        }
        catch (System.Reflection.ReflectionTypeLoadException ex)
        {
            types = ex.Types;
        }

        return types
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IModelIndependentCapability).IsAssignableFrom(t))
            .Select(t => t!)
            .OrderBy(t => t.Name, StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// The marker switches off both the lock and the connection check, so adding it to a tool is a
    /// decision, not a detail. A new opt-out has to be added to this list on purpose.
    /// </summary>
    [Fact]
    public void OnlyTheKnownFileOnlyTools_OptOutOfTheLockAndTheConnectionCheck()
    {
        Assert.Equal(
            new[]
            {
                "GraphInfer",
                "GraphInferHints",
                "GraphQueryLineage",
                "ModelAnalyzeReport",
                "ModelThemeValidate",
                "ModelTmdlToBim",
                "ReportDecodeCapability",
                "ReportJsonCapability",
                "ReportPbirToLegacyCapability",
                "ReportRollback",
                "SubmitGapAnalysisFeedback"
            },
            CapabilitiesThatOptOut().Select(t => t.Name));
    }

    /// <summary>
    /// A tool that is handed the model connection can use it, and then it must not run outside the
    /// lock. This only looks at constructor parameters, so it catches the obvious case, not every one.
    /// </summary>
    [Fact]
    public void ToolsThatOptOut_AreNotHandedTheModelConnection()
    {
        var modelAccess = new[]
        {
            typeof(TomConnectionManager), typeof(IModelOperations), typeof(DaxQueryService), typeof(ModelStateCache)
        };

        var offenders = CapabilitiesThatOptOut()
            .SelectMany(type => type.GetConstructors()
                .SelectMany(constructor => constructor.GetParameters())
                .Where(parameter => modelAccess.Any(m => m.IsAssignableFrom(parameter.ParameterType)))
                .Select(parameter => $"{type.Name}({parameter.ParameterType.Name})"))
            .ToArray();

        Assert.Empty(offenders);
    }
}
