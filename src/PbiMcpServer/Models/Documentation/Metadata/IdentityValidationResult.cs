namespace PbiMcpServer.Models.Documentation.Metadata;

/// <summary>
/// Captures context identity validation findings for the AutoDoc run.
/// Identity is based on ABIS workspace + graph IDs (versioned model identifier).
/// </summary>
public record IdentityValidationResult(
    string? HeaderModelId,
    string? GraphId,
    string? WorkspaceId,
    string? ClientId,
    bool HasWorkspaceId,
    bool HasGraphId);

