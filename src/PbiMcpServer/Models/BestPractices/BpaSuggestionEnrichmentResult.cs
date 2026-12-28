namespace PbiMcpServer.Models.BestPractices;

public sealed class BpaSuggestionEnrichmentResult
{
    public bool Success { get; init; }
    public int EnrichedCount { get; init; }
    public int SkippedCount { get; init; }
    public string? Error { get; init; }
    public string? WorkspaceId { get; init; }
    public string? GraphId { get; init; }
}
