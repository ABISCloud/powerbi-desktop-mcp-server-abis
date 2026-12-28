using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PbiMcpServer.Models.Analysis;

/// <summary>
/// Measure dependency graph result for persistence and querying.
/// </summary>
public sealed class MeasureDependencyResult
{
    public string AnalysisId { get; init; } = Guid.NewGuid().ToString("N");
    public string? WorkspaceId { get; init; }
    public string? GraphId { get; init; }
    public DateTime AnalyzedAt { get; init; } = DateTime.UtcNow;

    public int TotalMeasures { get; init; }
    public IReadOnlyList<MeasureDependencyInfo> Dependencies { get; init; } = Array.Empty<MeasureDependencyInfo>();
}

public sealed class MeasureDependencyInfo
{
    public required string Measure { get; init; }
    public required string Table { get; init; }
    public IReadOnlyList<string> DependsOnMeasures { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DependsOnColumns { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string> DependsOnTables { get; init; } = Array.Empty<string>();
    public int DependencyDepth { get; init; }
    public bool IsCircular { get; init; }
}

public sealed class PersistedMeasureDependencies
{
    public string WorkspaceId { get; init; } = string.Empty;
    public string? GraphId { get; init; }
    public DateTime SavedAt { get; init; } = DateTime.UtcNow;

    [JsonPropertyName("measureDependencies")]
    public required MeasureDependencyResult Analysis { get; init; }
}













