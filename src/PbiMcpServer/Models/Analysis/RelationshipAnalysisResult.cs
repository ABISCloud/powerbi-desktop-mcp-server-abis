using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PbiMcpServer.Models.Analysis;

/// <summary>
/// Structured relationship analysis result suitable for persistence and markdown embedding.
/// </summary>
public sealed class RelationshipAnalysisResult
{
    public string AnalysisId { get; init; } = Guid.NewGuid().ToString("N");
    public string? WorkspaceId { get; init; }
    public string? GraphId { get; init; }
    public DateTime AnalyzedAt { get; init; } = DateTime.UtcNow;

    public int RelationshipCount { get; init; }
    public IReadOnlyList<RelationshipInfo> Relationships { get; init; } = Array.Empty<RelationshipInfo>();
}

public sealed class RelationshipInfo
{
    public required string Name { get; init; }
    public required string FromTable { get; init; }
    public required string FromColumn { get; init; }
    public string? FromColumnDataType { get; init; }
    public bool? FromColumnIsKey { get; init; }
    public string? FromTableStorageMode { get; init; }

    public required string ToTable { get; init; }
    public required string ToColumn { get; init; }
    public string? ToColumnDataType { get; init; }
    public bool? ToColumnIsKey { get; init; }
    public string? ToTableStorageMode { get; init; }
    public string? FromSourceTable { get; init; }
    public string? FromSourceSchema { get; init; }
    public string? FromSourceFqn { get; init; }
    public string? ToSourceTable { get; init; }
    public string? ToSourceSchema { get; init; }
    public string? ToSourceFqn { get; init; }

    public string Cardinality { get; init; } = "Unknown";
    public string CrossFilterDirection { get; init; } = "Unknown";
    public bool IsActive { get; init; }
    public bool IsBidirectional { get; init; }
    public string RelationshipType { get; init; } = "Regular";
    public bool HasReferentialIntegrity { get; init; }
    public bool JoinOnDate { get; init; }
    public bool RolePlayingDimension { get; init; }
    public string? RoleName { get; init; }

    public int? RelationshipOrder { get; init; }
    public bool IsManyToMany { get; init; }
    public bool IsAmbiguous { get; init; }
    public bool IsRlsRelevant { get; init; } = true;
    public bool FromChainedSource { get; init; }
    public bool ToChainedSource { get; init; }

    public string? Guid { get; init; }
    public string? CreatedTime { get; init; }
    public string? ModifiedTime { get; init; }
    public int? ModelViewIndex { get; init; }
}

public sealed class PersistedRelationships
{
    public string WorkspaceId { get; init; } = string.Empty;
    public string? GraphId { get; init; }
    public DateTime SavedAt { get; init; } = DateTime.UtcNow;

    [JsonPropertyName("relationships")]
    public required RelationshipAnalysisResult Analysis { get; init; }
}













