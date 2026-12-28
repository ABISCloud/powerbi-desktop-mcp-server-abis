using PbiMcpServer.Infrastructure.Robustness;
using Xunit;

namespace PbiMcpServer.Tests.Infrastructure.Robustness;

/// <summary>
/// Tests for DesktopSessionGuard port normalization.
///
/// Background: the guard compared raw connection strings, so a session captured before the connection
/// string was known (or captured from a bare port) reported a spurious
/// "Port changed from '' to 'localhost:54787'. Session invalidated." on the next write.
/// </summary>
public class DesktopSessionGuardPortTests
{
    [Theory]
    [InlineData("54787", "localhost:54787")]
    [InlineData("localhost:54787", "localhost:54787")]
    [InlineData(" localhost:54787 ", "localhost:54787")]
    [InlineData("  54787  ", "localhost:54787")]
    public void NormalizePort_TreatsBareAndQualifiedPortsAsTheSameInstance(string input, string expected)
    {
        Assert.Equal(expected, DesktopSessionGuard.NormalizePort(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NormalizePort_MapsMissingPortToEmpty(string? input)
    {
        Assert.Equal(string.Empty, DesktopSessionGuard.NormalizePort(input));
    }

    [Fact]
    public void NormalizePort_KeepsDistinctPortsDistinct()
    {
        // A genuine Desktop restart on a new port must still be detectable.
        Assert.NotEqual(
            DesktopSessionGuard.NormalizePort("54787"),
            DesktopSessionGuard.NormalizePort("64081"));
    }
}
