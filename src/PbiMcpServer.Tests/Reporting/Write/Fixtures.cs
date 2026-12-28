namespace PbiMcpServer.Tests.Reporting.Write;

internal static class Fixtures
{
    private static string Path(string fileName) =>
        System.IO.Path.Combine(AppContext.BaseDirectory, "Reporting", "Write", "Fixtures", fileName);

    public static string Read(string fileName) => File.ReadAllText(Path(fileName));

    public const string Empty = "empty_report.json";
    public const string WithExistingPage = "report_with_existing_page.json";
    public const string WithAllVisualTypes = "report_with_all_visual_types.json";
    public const string MasterReference = "master_reference_report.json";
}
