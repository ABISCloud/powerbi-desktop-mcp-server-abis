using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

/// <summary>
/// Regression tests for the relationship property mapping (MCP_LIVE_MODEL_AUDIT.md, 2026-07-06
/// smoke-test findings): TOM's SingleColumnRelationship has no "Cardinality"/"CrossFilterDirection"
/// properties, so the old reflection-based code silently dropped both settings and read back "Unknown".
/// </summary>
public class RelationshipPropertyMapperTests
{
    private static SingleColumnRelationship NewRelationship() => new();

    [Theory]
    [InlineData("ManyToOne", RelationshipEndCardinality.Many, RelationshipEndCardinality.One)]
    [InlineData("OneToMany", RelationshipEndCardinality.One, RelationshipEndCardinality.Many)]
    [InlineData("OneToOne", RelationshipEndCardinality.One, RelationshipEndCardinality.One)]
    [InlineData("manytomany", RelationshipEndCardinality.Many, RelationshipEndCardinality.Many)]
    public void ApplyCardinality_SetsFromAndToCardinality(string input, RelationshipEndCardinality expectedFrom, RelationshipEndCardinality expectedTo)
    {
        var rel = NewRelationship();
        RelationshipPropertyMapper.ApplyCardinality(rel, input);
        Assert.Equal(expectedFrom, rel.FromCardinality);
        Assert.Equal(expectedTo, rel.ToCardinality);
    }

    [Fact]
    public void ApplyCardinality_InvalidValue_ThrowsWithValidValuesListed()
    {
        var rel = NewRelationship();
        var ex = Assert.Throws<ArgumentException>(() => RelationshipPropertyMapper.ApplyCardinality(rel, "Sideways"));
        Assert.Contains("ManyToOne", ex.Message);
    }

    [Theory]
    [InlineData("Single", CrossFilteringBehavior.OneDirection)]
    [InlineData("OneDirection", CrossFilteringBehavior.OneDirection)]
    [InlineData("Both", CrossFilteringBehavior.BothDirections)]
    [InlineData("bothdirections", CrossFilteringBehavior.BothDirections)]
    [InlineData("Automatic", CrossFilteringBehavior.Automatic)]
    public void ApplyCrossFilterDirection_SetsCrossFilteringBehavior(string input, CrossFilteringBehavior expected)
    {
        var rel = NewRelationship();
        RelationshipPropertyMapper.ApplyCrossFilterDirection(rel, input);
        Assert.Equal(expected, rel.CrossFilteringBehavior);
    }

    [Fact]
    public void ApplyCrossFilterDirection_InvalidValue_Throws()
    {
        var rel = NewRelationship();
        Assert.Throws<ArgumentException>(() => RelationshipPropertyMapper.ApplyCrossFilterDirection(rel, "Diagonal"));
    }

    [Fact]
    public void Apply_ReturnsChangedFlag_AndIsIdempotent()
    {
        var rel = NewRelationship();
        Assert.True(RelationshipPropertyMapper.ApplyCrossFilterDirection(rel, "Both"));
        Assert.False(RelationshipPropertyMapper.ApplyCrossFilterDirection(rel, "Both"));

        RelationshipPropertyMapper.ApplyCardinality(rel, "OneToOne");
        Assert.False(RelationshipPropertyMapper.ApplyCardinality(rel, "OneToOne"));
        Assert.True(RelationshipPropertyMapper.ApplyCardinality(rel, "ManyToOne"));
    }

    [Fact]
    public void Describe_RoundTripsFriendlyNames_InsteadOfUnknown()
    {
        var rel = NewRelationship();
        RelationshipPropertyMapper.ApplyCardinality(rel, "ManyToMany");
        RelationshipPropertyMapper.ApplyCrossFilterDirection(rel, "Both");

        Assert.Equal("ManyToMany", RelationshipPropertyMapper.DescribeCardinality(rel));
        Assert.Equal("Both", RelationshipPropertyMapper.DescribeCrossFilterDirection(rel));
    }
}
