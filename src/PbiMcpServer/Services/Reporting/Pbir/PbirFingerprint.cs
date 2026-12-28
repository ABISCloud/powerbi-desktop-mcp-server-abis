using System.Security.Cryptography;
using System.Text;

namespace PbiMcpServer.Services.Reporting.Pbir;

/// <summary>
/// Content fingerprint of everything under a report's definition folder. ABIS Desktop computes the same
/// value, so both can tell whether a converted file still matches its source: for each file, sorted by
/// the UTF-8 bytes of its relative path, "path\0sha256\n"; then the SHA-256 of all of that.
/// </summary>
public static class PbirFingerprint
{
    public static string Compute(string reportRoot)
    {
        var definition = Path.Combine(reportRoot, "definition");
        var files = Directory.EnumerateFiles(definition, "*", SearchOption.AllDirectories)
            .Select(file => (File: file, Name: Path.GetRelativePath(definition, file).Replace('\\', '/')))
            .ToList();
        files.Sort((a, b) => Encoding.UTF8.GetBytes(a.Name).AsSpan().SequenceCompareTo(Encoding.UTF8.GetBytes(b.Name)));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (file, name) in files)
        {
            var fileHash = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));
            hash.AppendData(Encoding.UTF8.GetBytes($"{name}\0{fileHash}\n"));
        }

        return "sha256:" + Convert.ToHexStringLower(hash.GetHashAndReset());
    }
}
