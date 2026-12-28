using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Moq;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Infrastructure.Formatting;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using PbiMcpServer.Services.Reporting.Write;
using Xunit;

namespace PbiMcpServer.Tests.Infrastructure.Formatting;

/// <summary>
/// What the sidecar returns and writes must not depend on the machine's time zone or locale.
///
/// Regressions:
/// - run_dax and profile_columns converted model dates to UTC, so on a CET machine 2024-01-01 00:00
///   came back as 2023-12-31T23:00:00.000Z.
/// - report_write_page formatted numbers with the current culture, so on a German-locale machine it
///   wrote "12,5D" and "10,5pt" into report.json, which Power BI does not accept.
/// </summary>
public class LocaleIndependenceTests
{
    private static void UnderCulture(string cultureName, Action action)
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // ── Dates ─────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Utc)]
    public void ModelDate_IsReturnedAsStored_WithoutZoneConversion(DateTimeKind kind)
    {
        var midnight = new DateTime(2024, 1, 1, 0, 0, 0, kind);
        var afternoon = new DateTime(2024, 6, 30, 13, 45, 7, 250, kind);

        Assert.Equal("2024-01-01T00:00:00.000", ModelDateTimeFormat.Format(midnight));
        Assert.Equal("2024-06-30T13:45:07.250", ModelDateTimeFormat.Format(afternoon));
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("th-TH")] // Buddhist calendar: the year would read 2567
    [InlineData("ar-SA")] // Hijri calendar
    public void ModelDate_UsesGregorianCalendar_UnderAnyCulture(string cultureName)
    {
        UnderCulture(cultureName, () =>
            Assert.Equal("2024-01-01T00:00:00.000", ModelDateTimeFormat.Format(new DateTime(2024, 1, 1))));
    }

    [Fact]
    public void ValueWithAnOffset_IsReturnedAsUtcInstant()
    {
        var instant = new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.FromHours(1));

        Assert.Equal("2023-12-31T23:00:00.000Z", ModelDateTimeFormat.Format(instant));
    }

    [Fact(Timeout = 5000)]
    public async Task RunDax_ReturnsModelDatesAsStored()
    {
        var table = new DataTable();
        table.Columns.Add("Date", typeof(DateTime));
        table.Rows.Add(new DateTime(2024, 1, 1));

        var daxService = new Mock<DaxQueryService>(new TomConnectionManager(), null);
        daxService
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(table);
        var capability = new RunDax(daxService.Object, null, null);

        using var arguments = JsonDocument.Parse(@"{""query"":""EVALUATE ROW(\""Date\"", DATE(2024,1,1))""}");
        var result = await capability.HandleAsync(arguments.RootElement);
        var json = JsonDocument.Parse(JsonSerializer.Serialize(result)).RootElement;

        Assert.True(json.GetProperty("success").GetBoolean());
        Assert.Equal("2024-01-01T00:00:00.000", json.GetProperty("rows")[0].GetProperty("Date").GetString());
    }

    /// <summary>A culture whose "not a number" and infinity texts differ from the invariant ones.</summary>
    private static CultureInfo CultureWithItsOwnNumberWords()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NaNSymbol = "keine Zahl";
        culture.NumberFormat.PositiveInfinitySymbol = "unendlich";
        culture.NumberFormat.NegativeInfinitySymbol = "-unendlich";
        return culture;
    }

    [Fact(Timeout = 5000)]
    public async Task RunDax_ReturnsNotANumberAndInfinity_TheSameUnderAnyCulture()
    {
        var table = new DataTable();
        table.Columns.Add("NaN", typeof(double));
        table.Columns.Add("Up", typeof(double));
        table.Columns.Add("Down", typeof(double));
        table.Columns.Add("Half", typeof(double));
        table.Rows.Add(double.NaN, double.PositiveInfinity, double.NegativeInfinity, 0.5);

        var daxService = new Mock<DaxQueryService>(new TomConnectionManager(), null);
        daxService
            .Setup(s => s.ExecuteQueryAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(table);
        var capability = new RunDax(daxService.Object, null, null);

        var previous = CultureInfo.CurrentCulture;
        JsonElement row;
        try
        {
            CultureInfo.CurrentCulture = CultureWithItsOwnNumberWords();
            using var arguments = JsonDocument.Parse(@"{""query"":""EVALUATE ROW(\""x\"", 1)""}");
            var result = await capability.HandleAsync(arguments.RootElement);
            row = JsonDocument.Parse(JsonSerializer.Serialize(result)).RootElement.GetProperty("rows")[0];
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }

        Assert.Equal("NaN", row.GetProperty("NaN").GetString());
        Assert.Equal("Infinity", row.GetProperty("Up").GetString());
        Assert.Equal("-Infinity", row.GetProperty("Down").GetString());
        Assert.Equal(0.5, row.GetProperty("Half").GetDouble());
    }

    [Fact]
    public void ProfileColumns_ReturnsDatesAndSpecialNumbers_TheSameUnderAnyCulture()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureWithItsOwnNumberWords();

            Assert.Equal("2024-01-01T00:00:00.000", ProfileColumns.SerializeValue(new DateTime(2024, 1, 1)));
            Assert.Equal(
                "2024-06-30T13:45:07.250",
                ProfileColumns.SerializeValue(new DateTime(2024, 6, 30, 13, 45, 7, 250, DateTimeKind.Local)));
            Assert.Equal("NaN", ProfileColumns.SerializeValue(double.NaN));
            Assert.Equal("Infinity", ProfileColumns.SerializeValue(double.PositiveInfinity));
            Assert.Equal("-Infinity", ProfileColumns.SerializeValue(float.NegativeInfinity));
            Assert.Equal(0.5, ProfileColumns.SerializeValue(0.5));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    // ── Numbers written into report.json ──────────────────────────────────────

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("en-US")]
    public void TextboxFontSize_UsesDotAsDecimalSeparator(string cultureName)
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
            Text = "Title",
            TextFontSize = 10.5
        };

        UnderCulture(cultureName, () =>
        {
            var visual = ReportVisualJsonBuilder.Build(spec);

            Assert.Contains("10.5pt", visual["config"]!.GetValue<string>());
            Assert.DoesNotContain("10,5pt", visual["config"]!.GetValue<string>());
        });
    }

    [Theory]
    [InlineData("de-DE")]
    [InlineData("fr-FR")]
    [InlineData("en-US")]
    public void PageFillTransparency_UsesDotAsDecimalSeparator(string cultureName)
    {
        var editor = new ReportJsonDocumentEditor();
        var root = editor.ReadDocument(@"{""sections"":[]}");
        var spec = new PageWriteSpec
        {
            PageName = "Dashboard",
            Mode = "upsert",
            Visuals = Array.Empty<VisualSpec>(),
            Background = new PageFillSpec { Color = "#0E1216", Transparency = 12.5 }
        };

        UnderCulture(cultureName, () => editor.UpsertPage(root, spec, Array.Empty<JsonObject>()));

        var transparency = JsonDocument.Parse(editor.Serialize(root)).RootElement
            .GetProperty("sections")[0].GetProperty("objects").GetProperty("background")[0]
            .GetProperty("properties").GetProperty("transparency")
            .GetProperty("expr").GetProperty("Literal").GetProperty("Value").GetString();

        Assert.Equal("12.5D", transparency);
    }
}
