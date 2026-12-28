namespace PbiMcpServer.Tests.Reporting.Pbir;

/// <summary>A copy of the made-up fixture project in a temporary folder, for tests that change or add files.</summary>
internal sealed class PbirProject : IDisposable
{
    public static readonly string FixtureFolder = Path.Combine(AppContext.BaseDirectory, "Reporting", "Pbir", "Fixtures");

    public PbirProject()
    {
        Folder = Path.Combine(Path.GetTempPath(), "pbir_tests_" + Guid.NewGuid().ToString("N"));
        Report = Path.Combine(Folder, "Sample.Report");
        var source = Path.Combine(FixtureFolder, "Sample.Report");
        foreach (var file in Directory.GetFiles(source, "*", SearchOption.AllDirectories))
            Write(Path.Combine("Sample.Report", Path.GetRelativePath(source, file)), File.ReadAllText(file));
        Write("Sample.pbip", """{ "version": "1.0", "artifacts": [{ "report": { "path": "Sample.Report" } }] }""");
    }

    public string Folder { get; }

    public string Report { get; }

    public string PathOf(params string[] parts) => Path.Combine(new[] { Folder }.Concat(parts).ToArray());

    public string Write(string relativePath, string content)
    {
        var path = Path.GetFullPath(Path.Combine(Folder, relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    /// <summary>Every report file with its content, to prove that a tool left the project alone.</summary>
    public Dictionary<string, string> Snapshot() => Directory
        .GetFiles(Report, "*", SearchOption.AllDirectories)
        .ToDictionary(file => file, File.ReadAllText);

    public void Dispose() => Directory.Delete(Folder, recursive: true);
}
