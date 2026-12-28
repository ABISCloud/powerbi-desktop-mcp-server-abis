namespace PbiMcpServer.Services.Abis;

/// <summary>
/// The one place that knows where ABIS Desktop keeps its metafiles:
/// %APPDATA%\app_abis_desktop\metafiles, with one subfolder per workspace.
/// </summary>
internal static class AbisMetafilesFolder
{
    /// <summary>The real folder of the current user.</summary>
    internal static string DefaultRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "app_abis_desktop",
        "metafiles");

    /// <summary>
    /// For tests only: another folder to use instead of <see cref="DefaultRoot"/>. The test project sets it
    /// once, before any test runs, and never changes it, so parallel tests can't affect each other.
    /// </summary>
    internal static string? RootOverride { get; set; }

    internal static string Root => RootOverride ?? DefaultRoot;
}
