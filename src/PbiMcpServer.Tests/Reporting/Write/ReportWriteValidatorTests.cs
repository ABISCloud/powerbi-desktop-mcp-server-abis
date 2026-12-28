using System.Text.Json.Nodes;
using PbiMcpServer.Services.Reporting;
using PbiMcpServer.Services.Reporting.Write;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

public class ReportWriteValidatorTests
{
    private static VisualSpec CardSpec(string id) => new()
    {
        Type = "card",
        X = 0,
        Y = 0,
        Width = 100,
        Height = 100,
        Fields = new[] { new FieldRef { Table = "Sales", Name = "TotalSalesAmount", Kind = FieldKind.Measure } },
        DeterministicId = id
    };

    private static string BuildReportWithVisual(JsonObject visualContainer, string pageName = "Page1")
    {
        var report = new JsonObject
        {
            ["sections"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = "Section1",
                    ["displayName"] = pageName,
                    ["visualContainers"] = new JsonArray { visualContainer }
                }
            }
        };
        return report.ToJsonString();
    }

    private static ReportWriteValidator Validator() => new(new ReportJsonAnalyzer());

    [Fact]
    public void CleanWrite_IsValid()
    {
        var spec = CardSpec("card1");
        var vc = ReportVisualJsonBuilder.Build(spec);
        var json = BuildReportWithVisual(vc);

        var result = Validator().Validate(json, "Page1", new[] { spec });

        Assert.True(result.Valid);
        Assert.Empty(result.StructuralErrors);
        Assert.Empty(result.EntityUsageErrors);
    }

    [Fact]
    public void MissingConfig_FailsStructurally()
    {
        var spec = CardSpec("card1");
        var vc = ReportVisualJsonBuilder.Build(spec);
        vc.Remove("config");
        var json = BuildReportWithVisual(vc);

        var result = Validator().Validate(json, "Page1", new[] { spec });

        Assert.False(result.Valid);
        Assert.Contains(result.StructuralErrors, e => e.Contains("config"));
    }

    [Fact]
    public void UnknownVisualType_FailsStructurally()
    {
        var spec = CardSpec("card1");
        var vc = ReportVisualJsonBuilder.Build(spec);
        var config = JsonNode.Parse(vc["config"]!.GetValue<string>())!.AsObject();
        config["singleVisual"]!["visualType"] = "matrix";
        vc["config"] = config.ToJsonString();
        var json = BuildReportWithVisual(vc);

        var result = Validator().Validate(json, "Page1", new[] { spec });

        Assert.False(result.Valid);
        Assert.Contains(result.StructuralErrors, e => e.Contains("visualType"));
    }

    [Fact]
    public void EmptyProjections_FailsStructurally()
    {
        var spec = CardSpec("card1");
        var vc = ReportVisualJsonBuilder.Build(spec);
        var config = JsonNode.Parse(vc["config"]!.GetValue<string>())!.AsObject();
        config["singleVisual"]!["projections"] = new JsonObject();
        vc["config"] = config.ToJsonString();
        var json = BuildReportWithVisual(vc);

        var result = Validator().Validate(json, "Page1", new[] { spec });

        Assert.False(result.Valid);
        Assert.Contains(result.StructuralErrors, e => e.Contains("projection"));
    }

    [Fact]
    public void DuplicateVisualIds_FailStructurally()
    {
        var spec = CardSpec("card1");
        var vc1 = ReportVisualJsonBuilder.Build(spec);
        var vc2 = ReportVisualJsonBuilder.Build(spec); // same DeterministicId -> duplicate

        var report = new JsonObject
        {
            ["sections"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = "Section1",
                    ["displayName"] = "Page1",
                    ["visualContainers"] = new JsonArray { vc1, vc2 }
                }
            }
        };

        var result = Validator().Validate(report.ToJsonString(), "Page1", new[] { spec });

        Assert.False(result.Valid);
        Assert.Contains(result.StructuralErrors, e => e.Contains("Duplicate"));
    }

    [Fact]
    public void MissingExpectedVisual_FailsStructurally()
    {
        var spec = CardSpec("card-not-actually-written");
        var json = BuildReportWithVisual(new JsonObject
        {
            ["x"] = 0,
            ["y"] = 0,
            ["z"] = 0,
            ["width"] = 100,
            ["height"] = 100,
            ["config"] = "{}"
        });

        var result = Validator().Validate(json, "Page1", new[] { spec });

        Assert.False(result.Valid);
        Assert.Contains(result.StructuralErrors, e => e.Contains("expected to be written"));
    }
}
