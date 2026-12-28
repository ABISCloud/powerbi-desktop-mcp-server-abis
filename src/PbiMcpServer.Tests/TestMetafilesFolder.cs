using System.Runtime.CompilerServices;
using PbiMcpServer.Services.Abis;
using PbiMcpServer.Services.Documentation;
using Xunit;

namespace PbiMcpServer.Tests;

/// <summary>
/// Points the whole test run at an empty temp folder instead of the developer's real ABIS Desktop
/// metafiles. Runs before the first test, so no test has to remember it.
/// </summary>
internal static class TestMetafilesFolder
{
    internal static string Root { get; } =
        Path.Combine(Path.GetTempPath(), "PbiMcpServer.Tests", $"metafiles-{Guid.NewGuid():N}");

#pragma warning disable CA2255 // Meant for application code; a test assembly has no other hook this early.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Redirect()
    {
        AbisMetafilesFolder.RootOverride = Root;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                if (Directory.Exists(Root))
                    Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
                // A leftover temp folder is harmless.
            }
            catch (UnauthorizedAccessException)
            {
            }
        };
    }
}

public class TestMetafilesFolderTests
{
    [Fact]
    public void Tests_DoNotUseTheRealMetafilesFolder()
    {
        var workspaceDir = new AutodocOutputDirectoryService().GetWorkspaceDirectory("ws-1");

        Assert.Equal(Path.Combine(TestMetafilesFolder.Root, "ws-1"), workspaceDir);
        Assert.False(workspaceDir.StartsWith(AbisMetafilesFolder.DefaultRoot, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DefaultRoot_IsTheAbisDesktopFolderInAppData()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        Assert.Equal(Path.Combine(appData, "app_abis_desktop", "metafiles"), AbisMetafilesFolder.DefaultRoot);
    }
}
