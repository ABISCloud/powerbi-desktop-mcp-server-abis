using Xunit;

namespace PbiMcpServer.Tests;

/// <summary>
/// For tests that change process-wide state such as environment variables. Classes in this
/// collection never run at the same time as any other test, so a variable they set cannot leak
/// into an unrelated test. Each class must restore what it changed.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ProcessEnvironmentCollection
{
    public const string Name = "Process environment";
}
