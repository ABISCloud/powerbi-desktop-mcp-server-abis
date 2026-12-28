using System.Text.Json.Nodes;

namespace PbiMcpServer.Services.Reporting.Write;

public enum FieldKind
{
    Column,
    Measure
}

/// <summary>
/// A resolved reference to a table column or measure in the live model.
/// QueryRef follows the community-documented "TableName.FieldName" convention used by
/// report.json's singleVisual.projections[*].queryRef — this is a best-guess convention,
/// not verified against real Desktop output (see ReportVisualJsonBuilder remarks).
/// </summary>
public sealed class FieldRef
{
    public required string Table { get; init; }
    public required string Name { get; init; }
    public required FieldKind Kind { get; init; }

    public string QueryRef => $"{Table}.{Name}";
}

public sealed class VisualSpec
{
    public required string Type { get; init; }
    public required double X { get; init; }
    public required double Y { get; init; }
    public required double Width { get; init; }
    public required double Height { get; init; }
    public required IReadOnlyList<FieldRef> Fields { get; init; }
    public required string DeterministicId { get; init; }

    /// <summary>
    /// Raw visual-level formatting passthrough. Merged key-by-key into
    /// config.singleVisual.objects (caller-supplied keys win). Contents are not
    /// interpreted — Desktop is tolerant of unknown properties.
    /// </summary>
    public JsonObject? Objects { get; init; }

    /// <summary>Textbox content. '\n' splits into separate paragraphs. Ignored for other types.</summary>
    public string? Text { get; init; }

    /// <summary>Textbox font size in points (rendered as "NNpt"). Ignored for other types.</summary>
    public double? TextFontSize { get; init; }

    /// <summary>Textbox text color (hex, e.g. "#8798A6"). Ignored for other types.</summary>
    public string? TextColor { get; init; }
}

/// <summary>A solid fill for a page-level object (background/outspace).</summary>
public sealed class PageFillSpec
{
    public required string Color { get; init; }
    public double Transparency { get; init; }
}

public sealed class PageWriteSpec
{
    public required string PageName { get; init; }
    public required string Mode { get; init; }
    public required IReadOnlyList<VisualSpec> Visuals { get; init; }

    /// <summary>Canvas background (section.objects.background). Applied on create and update.</summary>
    public PageFillSpec? Background { get; init; }

    /// <summary>Wallpaper outside the canvas (section.objects.outspace). Applied on create and update.</summary>
    public PageFillSpec? Wallpaper { get; init; }

    /// <summary>Canvas width in px. Applied on create and update; new pages default to 1280.</summary>
    public double? PageWidth { get; init; }

    /// <summary>Canvas height in px. Applied on create and update; new pages default to 720.</summary>
    public double? PageHeight { get; init; }
}
