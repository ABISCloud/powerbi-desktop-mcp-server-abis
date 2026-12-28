using System.Text.Json;
using System.Text.Json.Nodes;
using PbiMcpServer.Services.Reporting;
using PbiMcpServer.Services.Reporting.Write;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

/// <summary>
/// Closes the loop on the one safety check that exists today: every visual builder must produce a
/// config shape that ReportJsonAnalyzer (the existing reader) recognizes as bound (non-empty Entities).
/// </summary>
public class ReportVisualJsonBuilderTests
{
    private static string WrapAsReport(JsonObject visualContainer)
    {
        var report = new JsonObject
        {
            ["sections"] = new JsonArray
            {
                new JsonObject
                {
                    ["name"] = "Section1",
                    ["displayName"] = "Page1",
                    ["visualContainers"] = new JsonArray { visualContainer }
                }
            }
        };
        return report.ToJsonString();
    }

    [Fact]
    public void Card_ProducesNonEmptyEntities()
    {
        var spec = new VisualSpec
        {
            Type = "card",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[] { new FieldRef { Table = "Sales", Name = "TotalSalesAmount", Kind = FieldKind.Measure } },
            DeterministicId = "card1"
        };

        var vc = ReportVisualJsonBuilder.Build(spec);
        var analysis = new ReportJsonAnalyzer().Analyze(WrapAsReport(vc), "detailed");

        var visual = Assert.Single(analysis.Pages[0].Visuals!);
        Assert.Equal("card", visual.VisualType);
        Assert.Contains("Sales.TotalSalesAmount", visual.Entities);
    }

    [Fact]
    public void Slicer_ProducesNonEmptyEntities()
    {
        var spec = new VisualSpec
        {
            Type = "slicer",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[] { new FieldRef { Table = "Customer", Name = "Country", Kind = FieldKind.Column } },
            DeterministicId = "slicer1"
        };

        var vc = ReportVisualJsonBuilder.Build(spec);
        var analysis = new ReportJsonAnalyzer().Analyze(WrapAsReport(vc), "detailed");

        var visual = Assert.Single(analysis.Pages[0].Visuals!);
        Assert.Equal("slicer", visual.VisualType);
        Assert.Contains("Customer.Country", visual.Entities);
    }

    [Fact]
    public void ClusteredColumnChart_ProducesNonEmptyEntitiesForBothFields()
    {
        var spec = new VisualSpec
        {
            Type = "clusteredColumnChart",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[]
            {
                new FieldRef { Table = "Product", Name = "Category", Kind = FieldKind.Column },
                new FieldRef { Table = "Sales", Name = "TotalSalesAmount", Kind = FieldKind.Measure }
            },
            DeterministicId = "chart1"
        };

        var vc = ReportVisualJsonBuilder.Build(spec);
        var analysis = new ReportJsonAnalyzer().Analyze(WrapAsReport(vc), "detailed");

        var visual = Assert.Single(analysis.Pages[0].Visuals!);
        Assert.Equal("clusteredColumnChart", visual.VisualType);
        Assert.Contains("Product.Category", visual.Entities);
        Assert.Contains("Sales.TotalSalesAmount", visual.Entities);
    }

    [Fact]
    public void UnsupportedType_Throws()
    {
        var spec = new VisualSpec
        {
            Type = "matrix",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[] { new FieldRef { Table = "Sales", Name = "TotalSalesAmount", Kind = FieldKind.Measure } },
            DeterministicId = "x1"
        };

        Assert.Throws<ArgumentException>(() => ReportVisualJsonBuilder.Build(spec));
    }

    [Theory]
    [InlineData("lineChart")]
    [InlineData("barChart")]
    [InlineData("clusteredBarChart")]
    public void CategoryYCharts_ProduceNonEmptyEntitiesForBothFields(string visualType)
    {
        var spec = new VisualSpec
        {
            Type = visualType,
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[]
            {
                new FieldRef { Table = "FactEvents", Name = "minute", Kind = FieldKind.Column },
                new FieldRef { Table = "FactEvents", Name = "KPI_GoalCount", Kind = FieldKind.Measure }
            },
            DeterministicId = $"{visualType}1"
        };

        var vc = ReportVisualJsonBuilder.Build(spec);
        var analysis = new ReportJsonAnalyzer().Analyze(WrapAsReport(vc), "detailed");

        var visual = Assert.Single(analysis.Pages[0].Visuals!);
        Assert.Equal(visualType, visual.VisualType);
        Assert.Contains("FactEvents.minute", visual.Entities);
        Assert.Contains("FactEvents.KPI_GoalCount", visual.Entities);
    }

    [Fact]
    public void ScatterChart_ProducesCategoryXAndYBuckets()
    {
        var spec = new VisualSpec
        {
            Type = "scatterChart",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[]
            {
                new FieldRef { Table = "DimTeam", Name = "TeamName", Kind = FieldKind.Column },
                new FieldRef { Table = "FactEvents", Name = "minute", Kind = FieldKind.Column },
                new FieldRef { Table = "FactEvents", Name = "KPI_GoalCount", Kind = FieldKind.Measure }
            },
            DeterministicId = "scatter1"
        };

        var vc = ReportVisualJsonBuilder.Build(spec);
        var config = JsonNode.Parse(vc["config"]!.GetValue<string>())!;
        var projections = config["singleVisual"]!["projections"]!.AsObject();

        Assert.Equal("DimTeam.TeamName", projections["Category"]![0]!["queryRef"]!.GetValue<string>());
        Assert.Equal("FactEvents.minute", projections["X"]![0]!["queryRef"]!.GetValue<string>());
        Assert.Equal("FactEvents.KPI_GoalCount", projections["Y"]![0]!["queryRef"]!.GetValue<string>());

        var analysis = new ReportJsonAnalyzer().Analyze(WrapAsReport(vc), "detailed");
        var visual = Assert.Single(analysis.Pages[0].Visuals!);
        Assert.Contains("FactEvents.minute", visual.Entities);
    }

    [Fact]
    public void ScatterChart_WithFewerThanThreeFields_Throws()
    {
        var spec = new VisualSpec
        {
            Type = "scatterChart",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[]
            {
                new FieldRef { Table = "FactEvents", Name = "minute", Kind = FieldKind.Column },
                new FieldRef { Table = "FactEvents", Name = "KPI_GoalCount", Kind = FieldKind.Measure }
            },
            DeterministicId = "scatter2"
        };

        Assert.Throws<ArgumentException>(() => ReportVisualJsonBuilder.Build(spec));
    }

    [Theory]
    [InlineData("tableEx")]
    [InlineData("multiRowCard")]
    public void ValuesVisuals_AcceptMultipleFieldsInOrder(string visualType)
    {
        var spec = new VisualSpec
        {
            Type = visualType,
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[]
            {
                new FieldRef { Table = "DimPlayerNotes", Name = "Player", Kind = FieldKind.Column },
                new FieldRef { Table = "DimPlayerNotes", Name = "Tag", Kind = FieldKind.Column },
                new FieldRef { Table = "DimPlayerNotes", Name = "Note", Kind = FieldKind.Column }
            },
            DeterministicId = $"{visualType}1"
        };

        var vc = ReportVisualJsonBuilder.Build(spec);
        var config = JsonNode.Parse(vc["config"]!.GetValue<string>())!;
        var values = config["singleVisual"]!["projections"]!["Values"]!.AsArray();

        Assert.Equal(3, values.Count);
        Assert.Equal("DimPlayerNotes.Player", values[0]!["queryRef"]!.GetValue<string>());
        Assert.Equal("DimPlayerNotes.Note", values[2]!["queryRef"]!.GetValue<string>());

        var analysis = new ReportJsonAnalyzer().Analyze(WrapAsReport(vc), "detailed");
        var visual = Assert.Single(analysis.Pages[0].Visuals!);
        Assert.Equal(visualType, visual.VisualType);
        Assert.Contains("DimPlayerNotes.Player", visual.Entities);
    }

    [Fact]
    public void Textbox_ProducesParagraphsAndNoQuery()
    {
        var spec = new VisualSpec
        {
            Type = "textbox",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = Array.Empty<FieldRef>(),
            DeterministicId = "text1",
            Text = "Line one\nLine two",
            TextFontSize = 11,
            TextColor = "#8798A6"
        };

        var vc = ReportVisualJsonBuilder.Build(spec);
        var config = JsonNode.Parse(vc["config"]!.GetValue<string>())!;
        var singleVisual = config["singleVisual"]!.AsObject();

        Assert.Equal("textbox", singleVisual["visualType"]!.GetValue<string>());
        Assert.False(singleVisual.ContainsKey("prototypeQuery"));
        Assert.False(singleVisual.ContainsKey("projections"));

        var paragraphs = singleVisual["objects"]!["general"]![0]!["properties"]!["paragraphs"]!.AsArray();
        Assert.Equal(2, paragraphs.Count);
        var firstRun = paragraphs[0]!["textRuns"]![0]!;
        Assert.Equal("Line one", firstRun["value"]!.GetValue<string>());
        Assert.Equal("11pt", firstRun["textStyle"]!["fontSize"]!.GetValue<string>());
        Assert.Equal("#8798A6", firstRun["textStyle"]!["color"]!.GetValue<string>());
    }

    [Fact]
    public void Textbox_WithoutText_Throws()
    {
        var spec = new VisualSpec
        {
            Type = "textbox",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = Array.Empty<FieldRef>(),
            DeterministicId = "text2"
        };

        Assert.Throws<ArgumentException>(() => ReportVisualJsonBuilder.Build(spec));
    }

    [Fact]
    public void ObjectsPassthrough_MergesIntoSingleVisualObjects()
    {
        var callerObjects = JsonNode.Parse(
            """{"title":[{"properties":{"text":{"expr":{"Literal":{"Value":"'GOAL TIMELINE'"}}}}}]}""")!.AsObject();

        var spec = new VisualSpec
        {
            Type = "card",
            X = 0,
            Y = 0,
            Width = 100,
            Height = 100,
            Fields = new[] { new FieldRef { Table = "Sales", Name = "TotalSalesAmount", Kind = FieldKind.Measure } },
            DeterministicId = "card2",
            Objects = callerObjects
        };

        var vc = ReportVisualJsonBuilder.Build(spec);
        var config = JsonNode.Parse(vc["config"]!.GetValue<string>())!;
        var objects = config["singleVisual"]!["objects"]!.AsObject();

        Assert.Equal(
            "'GOAL TIMELINE'",
            objects["title"]![0]!["properties"]!["text"]!["expr"]!["Literal"]!["Value"]!.GetValue<string>());

        // Query bindings are unaffected by the objects merge.
        var analysis = new ReportJsonAnalyzer().Analyze(WrapAsReport(vc), "detailed");
        Assert.Contains("Sales.TotalSalesAmount", Assert.Single(analysis.Pages[0].Visuals!).Entities);
    }
}
