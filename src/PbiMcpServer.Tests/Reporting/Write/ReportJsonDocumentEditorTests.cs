using System.Text.Json;
using System.Text.Json.Nodes;
using PbiMcpServer.Services.Reporting.Write;
using Xunit;

namespace PbiMcpServer.Tests.Reporting.Write;

public class ReportJsonDocumentEditorTests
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

    [Fact]
    public void UpsertPage_OnEmptyReport_CreatesNewSection()
    {
        var editor = new ReportJsonDocumentEditor();
        var root = editor.ReadDocument(Fixtures.Read(Fixtures.Empty));
        var spec = new PageWriteSpec { PageName = "New Page", Mode = "upsert", Visuals = new[] { CardSpec("card1") } };
        var built = new[] { ReportVisualJsonBuilder.Build(spec.Visuals[0]) };

        editor.UpsertPage(root, spec, built);
        var json = JsonDocument.Parse(editor.Serialize(root)).RootElement;

        var sections = json.GetProperty("sections");
        Assert.Equal(1, sections.GetArrayLength());
        var section = sections[0];
        Assert.Equal("New Page", section.GetProperty("displayName").GetString());
        Assert.Equal(1, section.GetProperty("visualContainers").GetArrayLength());
    }

    [Fact]
    public void UpsertPage_MatchingExistingPageByDisplayName_AppendsVisual()
    {
        var editor = new ReportJsonDocumentEditor();
        var root = editor.ReadDocument(Fixtures.Read(Fixtures.WithExistingPage));
        var spec = new PageWriteSpec { PageName = "Overview", Mode = "upsert", Visuals = new[] { CardSpec("card1") } };
        var built = new[] { ReportVisualJsonBuilder.Build(spec.Visuals[0]) };

        editor.UpsertPage(root, spec, built);
        var json = JsonDocument.Parse(editor.Serialize(root)).RootElement;

        var sections = json.GetProperty("sections");
        Assert.Equal(1, sections.GetArrayLength()); // no new section created
        Assert.Equal(1, sections[0].GetProperty("visualContainers").GetArrayLength());
    }

    [Fact]
    public void UpsertPage_RepeatedDeterministicId_ReplacesInPlaceInsteadOfDuplicating()
    {
        var editor = new ReportJsonDocumentEditor();
        var root = editor.ReadDocument(Fixtures.Read(Fixtures.WithAllVisualTypes));

        // "card0000000000000001" is the id already baked into the fixture's card visual.
        var spec = new PageWriteSpec { PageName = "Overview", Mode = "upsert", Visuals = new[] { CardSpec("card0000000000000001") } };
        var built = new[] { ReportVisualJsonBuilder.Build(spec.Visuals[0]) };

        editor.UpsertPage(root, spec, built);
        var json = JsonDocument.Parse(editor.Serialize(root)).RootElement;

        var visuals = json.GetProperty("sections")[0].GetProperty("visualContainers");
        // Still 3 visuals total (card replaced in place, slicer + clusteredColumnChart untouched).
        Assert.Equal(3, visuals.GetArrayLength());
    }

    [Fact]
    public void UpsertPage_ReplacePageMode_ReplacesAllVisuals()
    {
        var editor = new ReportJsonDocumentEditor();
        var root = editor.ReadDocument(Fixtures.Read(Fixtures.WithAllVisualTypes));
        var spec = new PageWriteSpec { PageName = "Overview", Mode = "replace_page", Visuals = new[] { CardSpec("card1") } };
        var built = new[] { ReportVisualJsonBuilder.Build(spec.Visuals[0]) };

        editor.UpsertPage(root, spec, built);
        var json = JsonDocument.Parse(editor.Serialize(root)).RootElement;

        var visuals = json.GetProperty("sections")[0].GetProperty("visualContainers");
        Assert.Equal(1, visuals.GetArrayLength());
    }

    [Fact]
    public void UpsertPage_WithPageSizeAndFills_WritesSectionObjectsAndDimensions()
    {
        var editor = new ReportJsonDocumentEditor();
        var root = editor.ReadDocument(Fixtures.Read(Fixtures.Empty));
        var spec = new PageWriteSpec
        {
            PageName = "Dashboard",
            Mode = "upsert",
            Visuals = new[] { CardSpec("card1") },
            PageWidth = 1920,
            PageHeight = 1080,
            Background = new PageFillSpec { Color = "#0E1216", Transparency = 0 },
            Wallpaper = new PageFillSpec { Color = "#0E1216", Transparency = 0 }
        };
        var built = new[] { ReportVisualJsonBuilder.Build(spec.Visuals[0]) };

        editor.UpsertPage(root, spec, built);
        var json = JsonDocument.Parse(editor.Serialize(root)).RootElement;

        var section = json.GetProperty("sections")[0];
        Assert.Equal(1920, section.GetProperty("width").GetDouble());
        Assert.Equal(1080, section.GetProperty("height").GetDouble());

        var background = section.GetProperty("objects").GetProperty("background")[0].GetProperty("properties");
        Assert.Equal(
            "'#0E1216'",
            background.GetProperty("color").GetProperty("solid").GetProperty("color")
                .GetProperty("expr").GetProperty("Literal").GetProperty("Value").GetString());
        Assert.Equal(
            "0D",
            background.GetProperty("transparency").GetProperty("expr").GetProperty("Literal").GetProperty("Value").GetString());

        Assert.True(section.GetProperty("objects").TryGetProperty("outspace", out _));
    }

    [Fact]
    public void UpsertPage_OnExistingPage_AppliesPageSizeWithoutFillsWhenOmitted()
    {
        var editor = new ReportJsonDocumentEditor();
        var root = editor.ReadDocument(Fixtures.Read(Fixtures.WithExistingPage));
        var spec = new PageWriteSpec
        {
            PageName = "Overview",
            Mode = "upsert",
            Visuals = new[] { CardSpec("card1") },
            PageWidth = 1920,
            PageHeight = 1080
        };
        var built = new[] { ReportVisualJsonBuilder.Build(spec.Visuals[0]) };

        editor.UpsertPage(root, spec, built);
        var json = JsonDocument.Parse(editor.Serialize(root)).RootElement;

        var section = json.GetProperty("sections")[0];
        Assert.Equal(1920, section.GetProperty("width").GetDouble());
        Assert.Equal(1080, section.GetProperty("height").GetDouble());
        Assert.False(section.TryGetProperty("objects", out _)); // no fills requested -> untouched
    }
}
