using Microsoft.AnalysisServices.Tabular;

namespace PbiMcpServer.Services.Write;

/// <summary>
/// Maps the user-facing relationship vocabulary (cardinality: "ManyToOne"/"OneToOne"/... and
/// crossFilterDirection: "Single"/"Both") onto the actual TOM object model.
///
/// WHY THIS EXISTS: TOM's SingleColumnRelationship has NO properties named "Cardinality" or
/// "CrossFilterDirection" — the real properties are FromCardinality/ToCardinality
/// (RelationshipEndCardinality) and CrossFilteringBehavior (CrossFilteringBehavior enum with
/// OneDirection/BothDirections values). Earlier code in relationship_update and
/// pbi_write_relationship set the friendly names via reflection, which silently found no such
/// property and did nothing — writes were dropped and read-backs reported "Unknown"
/// (see MCP_LIVE_MODEL_AUDIT.md, 2026-07-06 smoke-test findings).
/// </summary>
public static class RelationshipPropertyMapper
{
    /// <summary>
    /// Applies a friendly cardinality value ("ManyToOne", "OneToMany", "OneToOne", "ManyToMany")
    /// to the relationship's FromCardinality/ToCardinality pair.
    /// Returns true if anything changed; throws ArgumentException for unrecognized values.
    /// </summary>
    public static bool ApplyCardinality(SingleColumnRelationship relationship, string cardinality)
    {
        var (from, to) = cardinality.Trim().ToLowerInvariant() switch
        {
            "manytoone" => (RelationshipEndCardinality.Many, RelationshipEndCardinality.One),
            "onetomany" => (RelationshipEndCardinality.One, RelationshipEndCardinality.Many),
            "onetoone" => (RelationshipEndCardinality.One, RelationshipEndCardinality.One),
            "manytomany" => (RelationshipEndCardinality.Many, RelationshipEndCardinality.Many),
            _ => throw new ArgumentException(
                $"Invalid cardinality '{cardinality}'. Valid values: ManyToOne, OneToMany, OneToOne, ManyToMany.")
        };

        var changed = false;
        if (relationship.FromCardinality != from)
        {
            relationship.FromCardinality = from;
            changed = true;
        }
        if (relationship.ToCardinality != to)
        {
            relationship.ToCardinality = to;
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// Applies a friendly cross-filter direction ("Single"/"OneDirection", "Both"/"BothDirections",
    /// "Automatic") to the relationship's CrossFilteringBehavior.
    /// Returns true if anything changed; throws ArgumentException for unrecognized values.
    /// </summary>
    public static bool ApplyCrossFilterDirection(SingleColumnRelationship relationship, string direction)
    {
        var behavior = direction.Trim().ToLowerInvariant() switch
        {
            "single" or "onedirection" => CrossFilteringBehavior.OneDirection,
            "both" or "bothdirections" => CrossFilteringBehavior.BothDirections,
            "automatic" => CrossFilteringBehavior.Automatic,
            _ => throw new ArgumentException(
                $"Invalid crossFilterDirection '{direction}'. Valid values: Single, Both, Automatic.")
        };

        if (relationship.CrossFilteringBehavior == behavior)
        {
            return false;
        }
        relationship.CrossFilteringBehavior = behavior;
        return true;
    }

    /// <summary>Derives the friendly cardinality string from the TOM From/To cardinality pair.</summary>
    public static string DescribeCardinality(SingleColumnRelationship relationship)
        => (relationship.FromCardinality, relationship.ToCardinality) switch
        {
            (RelationshipEndCardinality.Many, RelationshipEndCardinality.One) => "ManyToOne",
            (RelationshipEndCardinality.One, RelationshipEndCardinality.Many) => "OneToMany",
            (RelationshipEndCardinality.One, RelationshipEndCardinality.One) => "OneToOne",
            (RelationshipEndCardinality.Many, RelationshipEndCardinality.Many) => "ManyToMany",
            _ => $"{relationship.FromCardinality}To{relationship.ToCardinality}"
        };

    /// <summary>Derives the friendly cross-filter direction string from CrossFilteringBehavior.</summary>
    public static string DescribeCrossFilterDirection(SingleColumnRelationship relationship)
        => relationship.CrossFilteringBehavior switch
        {
            CrossFilteringBehavior.OneDirection => "Single",
            CrossFilteringBehavior.BothDirections => "Both",
            _ => relationship.CrossFilteringBehavior.ToString()
        };
}
