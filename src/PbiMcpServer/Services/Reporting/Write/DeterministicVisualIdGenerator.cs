using System.Security.Cryptography;
using System.Text;

namespace PbiMcpServer.Services.Reporting.Write;

/// <summary>
/// Produces a stable id for a visual from its page name, position within the request, and bound fields,
/// so re-running report_write_page with identical input upserts in place instead of duplicating visuals.
/// </summary>
public static class DeterministicVisualIdGenerator
{
    public static string Generate(string pageName, int visualIndex, IReadOnlyList<FieldRef> fields)
    {
        var key = $"{pageName}|{visualIndex}|{string.Join(",", fields.Select(f => $"{f.Table}.{f.Name}:{f.Kind}"))}";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(hash.AsSpan(0, 16)).ToLowerInvariant();
    }
}
