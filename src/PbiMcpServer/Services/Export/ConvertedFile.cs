using System.Security.Cryptography;
using System.Text;

namespace PbiMcpServer.Services.Export;

/// <summary>An output path that was refused, with a stable code.</summary>
public sealed class OutputPathException : Exception
{
    public const string InsideProjectFolder = "OUTPUT_INSIDE_PROJECT_FOLDER";
    public const string InvalidPath = "OUTPUT_PATH_INVALID";
    public const string FileExists = "OUTPUT_FILE_EXISTS";

    public OutputPathException(string code, string message) : base(message) => Code = code;

    public string Code { get; }
}

/// <summary>
/// Writes a file converted from a Power BI project. Never into the project's own &lt;Name&gt;.Report or
/// &lt;Name&gt;.SemanticModel folder: a second definition next to the real one makes it unclear which one counts,
/// and shows up as a stray file in the user's git repository.
/// </summary>
public static class ConvertedFile
{
    private static readonly string[] ProjectFolderSuffixes = { ".Report", ".SemanticModel", ".Dataset" };

    /// <summary>The path to write to: the caller's, once checked, or one in this server's own export folder.</summary>
    /// <param name="sourceFolder">The folder that was converted. Keeps default names of different projects apart.</param>
    /// <param name="mayReplace">Whether an existing file at a caller-given path is one this tool may replace.</param>
    public static string ResolvePath(string? outputPath, string sourceFolder, string fileName, Func<string, bool> mayReplace)
    {
        if (string.IsNullOrWhiteSpace(outputPath))
        {
            var source = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceFolder));
            var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source.ToLowerInvariant())))[..8];
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "PbiMcpServer", "exports", "converted", $"{Path.GetFileNameWithoutExtension(source)}-{id}", fileName);
        }

        var requested = outputPath.Trim();
        if (!Path.IsPathFullyQualified(requested))
            throw new OutputPathException(OutputPathException.InvalidPath, $"outputPath must be a full path: {requested}");

        var path = Path.GetFullPath(requested);
        if (Path.GetExtension(path).ToLowerInvariant() is not (".json" or ".bim"))
            throw new OutputPathException(OutputPathException.InvalidPath, $"outputPath must be a file ending in .json or .bim: {path}");

        for (var folder = Path.GetDirectoryName(path); folder != null; folder = Path.GetDirectoryName(folder))
        {
            var name = Path.GetFileName(folder);
            if (Same(folder, sourceFolder) || ProjectFolderSuffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)))
            {
                throw new OutputPathException(
                    OutputPathException.InsideProjectFolder,
                    $"outputPath is inside a Power BI project folder: {folder}. Choose a folder outside of it, for example next to the .pbip file.");
            }
        }

        if (Directory.Exists(path) || (File.Exists(path) && !mayReplace(path)))
        {
            throw new OutputPathException(
                OutputPathException.FileExists,
                $"There is already something else at outputPath, and it was not replaced: {path}. Choose another path.");
        }

        return path;
    }

    /// <summary>Writes to a temporary file first, so a failed write never leaves half a file behind.</summary>
    public static async Task WriteAsync(string path, string content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, content, cancellationToken);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static bool Same(string a, string b) => string.Equals(
        a, Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
}
