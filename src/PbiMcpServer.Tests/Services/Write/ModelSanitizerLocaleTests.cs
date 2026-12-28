using System.Linq;
using Microsoft.AnalysisServices.Tabular;
using PbiMcpServer.Services.Write;
using Xunit;

namespace PbiMcpServer.Tests.Services.Write;

/// <summary>
/// Tests for the unsupported-locale (LCID 4096) repair and dangling-partition detection.
///
/// Background: Power BI Desktop can write a culture such as "en-DE" into the .pbix. That culture has no
/// Windows LCID, resolves to 4096, and makes the engine reject every SaveChanges on the model with
/// "The '4096' locale is not supported" - including saves unrelated to the culture.
/// </summary>
public class ModelSanitizerLocaleTests
{
    [Theory]
    [InlineData("en-DE")]   // English language, German region - the case observed in production
    [InlineData("en-150")]  // English, Europe region
    public void FixUnsupportedModelCulture_RemapsUnsupportedCulture(string unsupportedCulture)
    {
        var model = new Model { Culture = unsupportedCulture };

        var fixes = ModelSanitizer.FixUnsupportedModelCulture(model);

        Assert.Equal(1, fixes);
        Assert.True(ModelSanitizer.IsSupportedCulture(model.Culture));
    }

    [Fact]
    public void FixUnsupportedModelCulture_PreservesAuthoredLanguage()
    {
        var model = new Model { Culture = "en-DE" };

        ModelSanitizer.FixUnsupportedModelCulture(model);

        // The language tag is what the author expressed; the region is what the engine cannot honour.
        Assert.Equal("en-US", model.Culture);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("de-AT")]
    [InlineData("fr-BE")]
    public void FixUnsupportedModelCulture_LeavesSupportedCultureAlone(string supportedCulture)
    {
        var model = new Model { Culture = supportedCulture };

        var fixes = ModelSanitizer.FixUnsupportedModelCulture(model);

        Assert.Equal(0, fixes);
        Assert.Equal(supportedCulture, model.Culture);
    }

    [Fact]
    public void FixUnsupportedModelCulture_LeavesEmptyCultureAlone()
    {
        // An unset culture is not broken - the engine substitutes its own default.
        var model = new Model { Culture = null };

        var fixes = ModelSanitizer.FixUnsupportedModelCulture(model);

        Assert.Equal(0, fixes);
    }

    [Theory]
    [InlineData("zzzz-ZZ")] // Refused by .NET on Windows, accepted on macOS and Linux
    [InlineData("xx-ZZ")]   // Accepted everywhere, but .NET knows no specific culture for it
    public void FixUnsupportedModelCulture_FallsBackWhenLanguageIsUnrecognisable(string unknownCulture)
    {
        var model = new Model { Culture = unknownCulture };

        var fixes = ModelSanitizer.FixUnsupportedModelCulture(model);

        Assert.Equal(1, fixes);
        Assert.Equal(ModelSanitizer.FallbackCulture, model.Culture);
    }

    [Fact]
    public void FixUnsupportedModelCulture_RemovesUnsupportedCultureEntries()
    {
        var model = new Model { Culture = "en-US" };
        model.Cultures.Add(new Culture { Name = "en-US" });
        model.Cultures.Add(new Culture { Name = "en-DE" });

        var fixes = ModelSanitizer.FixUnsupportedModelCulture(model);

        Assert.Equal(1, fixes);
        Assert.Single(model.Cultures);
        Assert.Equal("en-US", model.Cultures.Single().Name);
    }

    [Fact]
    public void SanitizeModel_RepairsCultureAsPartOfTheFullPass()
    {
        // The repair must run through the entry point the save pipeline actually calls.
        var model = new Model { Culture = "en-DE" };

        ModelSanitizer.SanitizeModel(model);

        Assert.True(ModelSanitizer.IsSupportedCulture(model.Culture));
    }

    [Fact]
    public void DetectDanglingPartitionReferences_FindsUndefinedGeneratedQuery()
    {
        var model = new Model();
        var table = new Table { Name = "Dim_Kennzahl" };
        table.Partitions.Add(new Partition
        {
            Name = "Dim_Kennzahl",
            Source = new MPartitionSource
            {
                Expression = "let Source = Partition_36686F87_B3FA_4760_A613_9C6D47A37170 in Source"
            }
        });
        model.Tables.Add(table);

        var findings = ModelSanitizer.DetectDanglingPartitionReferences(model);

        var finding = Assert.Single(findings);
        Assert.Contains("Dim_Kennzahl", finding);
        Assert.Contains("Partition_36686F87_B3FA_4760_A613_9C6D47A37170", finding);
    }

    [Fact]
    public void DetectDanglingPartitionReferences_IgnoresLocallyBoundQuery()
    {
        var model = new Model();
        var table = new Table { Name = "Sales" };
        table.Partitions.Add(new Partition
        {
            Name = "Sales",
            Source = new MPartitionSource
            {
                // The name is bound by a let step in the same expression, so it resolves.
                Expression =
                    "let Partition_36686F87_B3FA_4760_A613_9C6D47A37170 = #table({}, {}) " +
                    "in Partition_36686F87_B3FA_4760_A613_9C6D47A37170"
            }
        });
        model.Tables.Add(table);

        Assert.Empty(ModelSanitizer.DetectDanglingPartitionReferences(model));
    }

    [Fact]
    public void DetectDanglingPartitionReferences_IgnoresSharedNamedExpression()
    {
        var model = new Model();
        model.Expressions.Add(new NamedExpression
        {
            Name = "Partition_36686F87_B3FA_4760_A613_9C6D47A37170",
            Kind = ExpressionKind.M,
            Expression = "#table({}, {})"
        });
        var table = new Table { Name = "Sales" };
        table.Partitions.Add(new Partition
        {
            Name = "Sales",
            Source = new MPartitionSource
            {
                Expression = "let Source = Partition_36686F87_B3FA_4760_A613_9C6D47A37170 in Source"
            }
        });
        model.Tables.Add(table);

        Assert.Empty(ModelSanitizer.DetectDanglingPartitionReferences(model));
    }

    [Fact]
    public void DetectDanglingPartitionReferences_IgnoresHealthyModel()
    {
        var model = new Model();
        var table = new Table { Name = "Sales" };
        table.Partitions.Add(new Partition
        {
            Name = "Sales",
            Source = new MPartitionSource { Expression = "let Source = #table({}, {}) in Source" }
        });
        model.Tables.Add(table);

        Assert.Empty(ModelSanitizer.DetectDanglingPartitionReferences(model));
    }
}
