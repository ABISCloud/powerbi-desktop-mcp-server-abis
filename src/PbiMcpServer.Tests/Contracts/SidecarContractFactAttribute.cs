using Xunit;

namespace PbiMcpServer.Tests.Contracts;

/// <summary>
/// A test that checks our payloads against the JSON schemas of ABIS Desktop. Those schemas are part of the
/// ABIS Desktop repository, not of this one, so the test is skipped where they are not present.
/// </summary>
public sealed class SidecarContractFactAttribute : FactAttribute
{
    public const string SchemaDirectoryVariable = "ABIS_SIDECAR_SCHEMA_DIR";

    /// <summary>The folder with the schemas, or null when they are not on this machine.</summary>
    public static readonly string? SchemaDirectory = FindSchemaDirectory();

    public SidecarContractFactAttribute()
    {
        if (SchemaDirectory is null)
        {
            Skip = "Needs the ABIS Desktop JSON schemas, which are not part of this repository. " +
                   $"Set {SchemaDirectoryVariable} to the folder that holds them to run this test.";
        }
    }

    private static string? FindSchemaDirectory()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(SchemaDirectoryVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment) && Directory.Exists(fromEnvironment))
            return Path.GetFullPath(fromEnvironment);

        // Developers of both projects keep the two repositories next to each other.
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current != null; current = current.Parent)
        {
            var candidate = Path.Combine(
                current.FullName, "app_abis_desktop", "packages", "abis-core-mcp", "contracts", "sidecar");
            if (Directory.Exists(candidate))
                return candidate;
        }

        return null;
    }
}
