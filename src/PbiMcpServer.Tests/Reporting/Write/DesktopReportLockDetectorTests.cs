using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Reporting.Write;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

public class DesktopReportLockDetectorTests
{
    private static DesktopReportLockDetector BuildDetector() =>
        new(new PortDiscoveryService(logger: null, workspacePathOverride: "C:\\does-not-exist-xyz"));

    [Fact]
    public void IsReportJsonLocked_FileNotExclusivelyOpen_ReturnsFalse()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"report-{Guid.NewGuid():N}.json");
        File.WriteAllText(tempFile, "{}");
        try
        {
            Assert.False(BuildDetector().IsReportJsonLocked(tempFile));
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void IsReportJsonLocked_FileExclusivelyOpen_ReturnsTrue()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"report-{Guid.NewGuid():N}.json");
        File.WriteAllText(tempFile, "{}");
        try
        {
            using var exclusiveHandle = new FileStream(tempFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            Assert.True(BuildDetector().IsReportJsonLocked(tempFile));
        }
        finally
        {
            File.Delete(tempFile);
        }
    }

    [Fact]
    public void IsReportJsonLocked_FileDoesNotExist_ReturnsFalse()
    {
        var missingPath = Path.Combine(Path.GetTempPath(), $"missing-{Guid.NewGuid():N}.json");
        Assert.False(BuildDetector().IsReportJsonLocked(missingPath));
    }

    [Fact]
    public void AnyLiveDesktopSessionDetected_NoWorkspaceDir_ReturnsFalse()
    {
        Assert.False(BuildDetector().AnyLiveDesktopSessionDetected());
    }
}
