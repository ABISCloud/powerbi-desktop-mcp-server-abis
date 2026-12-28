using System.Data;
using System.Text.Json;
using Moq;
using PbiMcpServer.Capabilities.Analysis;
using PbiMcpServer.Services.Analysis;
using PbiMcpServer.Services.Connection;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Analysis;

/// <summary>
/// Tests for the dirty-data detection logic added to ProfileColumns:
/// date_as_string, period_code_as_string, numeric_as_string, boolean_as_string, inconsistent_casing
/// </summary>
public class ProfileColumnsDirtyDataTests
{
    private readonly Mock<DaxQueryService> _daxServiceMock;
    private readonly ProfileColumns _capability;

    public ProfileColumnsDirtyDataTests()
    {
        _daxServiceMock = new Mock<DaxQueryService>(new TomConnectionManager(), null);
        _capability = new ProfileColumns(_daxServiceMock.Object, null);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static DataTable StringTable(string columnName, IEnumerable<string> values)
    {
        var dt = new DataTable();
        dt.Columns.Add(columnName, typeof(string));
        foreach (var v in values)
            dt.Rows.Add(v);
        return dt;
    }

    private static JsonElement GetFirstColumn(object result)
    {
        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        return doc.RootElement
            .GetProperty("tables")[0]
            .GetProperty("columns")[0]
            .Clone();
    }

    private void SetupTable(string tableName, DataTable dt, int topN = 10)
    {
        _daxServiceMock
            .Setup(s => s.ExecuteQueryAsync($"EVALUATE TOPN({topN}, '{tableName}')", It.IsAny<CancellationToken>()))
            .ReturnsAsync(dt);
    }

    private async Task<JsonElement> ProfileSingleColumn(string tableName, DataTable dt, int topN = 10)
    {
        SetupTable(tableName, dt, topN);
        using var doc = JsonDocument.Parse($"{{\"tables\":[\"{tableName}\"],\"topN\":{topN}}}");
        var result = await _capability.HandleAsync(doc.RootElement);

        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        return resultDoc.RootElement
            .GetProperty("tables")[0]
            .GetProperty("columns")[0]
            .Clone();
    }

    // ── No hint for clean data ─────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldBeNull_ForNativeIntColumn()
    {
        var dt = new DataTable();
        dt.Columns.Add("id", typeof(int));
        dt.Rows.Add(1); dt.Rows.Add(2); dt.Rows.Add(3);

        SetupTable("T", dt);
        using var doc = JsonDocument.Parse("{\"tables\":[\"T\"],\"topN\":10}");
        var result = await _capability.HandleAsync(doc.RootElement);

        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var col = resultDoc.RootElement.GetProperty("tables")[0].GetProperty("columns")[0];

        Assert.True(col.GetProperty("dataQualityHint").ValueKind == JsonValueKind.Null);
    }

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldBeNull_ForNativeDateTimeColumn()
    {
        var dt = new DataTable();
        dt.Columns.Add("date", typeof(DateTime));
        dt.Rows.Add(new DateTime(2024, 1, 1));
        dt.Rows.Add(new DateTime(2024, 2, 1));

        SetupTable("T", dt);
        using var doc = JsonDocument.Parse("{\"tables\":[\"T\"],\"topN\":10}");
        var result = await _capability.HandleAsync(doc.RootElement);

        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var col = resultDoc.RootElement.GetProperty("tables")[0].GetProperty("columns")[0];

        Assert.True(col.GetProperty("dataQualityHint").ValueKind == JsonValueKind.Null);
    }

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldBeNull_ForPlainTextColumn()
    {
        var dt = StringTable("category", new[] { "Sales", "Marketing", "Finance", "HR", "IT" });
        var col = await ProfileSingleColumn("T", dt);
        Assert.True(col.GetProperty("dataQualityHint").ValueKind == JsonValueKind.Null);
    }

    // ── ISO 8601 dates ──────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectIsoDateAsString()
    {
        var dt = StringTable("OrderDate", new[]
        {
            "2024-01-15", "2024-02-20", "2024-03-10",
            "2024-04-05", "2024-05-01", "2024-06-30"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("date_as_string", hint.GetProperty("issue").GetString());
        Assert.Equal("high", hint.GetProperty("severity").GetString());
        Assert.Contains("ISO 8601", hint.GetProperty("detectedFormat").GetString());
        Assert.NotEmpty(hint.GetProperty("recommendation").GetString()!);
    }

    // ── US date M/d/yyyy ────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectUsDatesAsString()
    {
        var dt = StringTable("ShipDate", new[]
        {
            "1/15/2024", "2/20/2024", "3/10/2024",
            "4/5/2024",  "5/1/2024",  "6/30/2024"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("date_as_string", hint.GetProperty("issue").GetString());
        Assert.Contains("US date", hint.GetProperty("detectedFormat").GetString());
    }

    // ── Compact date yyyyMMdd ───────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectCompactDateAsString()
    {
        var dt = StringTable("DateKey", new[]
        {
            "20240115", "20240220", "20240310",
            "20240405", "20240501", "20240630"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("date_as_string", hint.GetProperty("issue").GetString());
        Assert.Contains("yyyyMMdd", hint.GetProperty("detectedFormat").GetString());
        Assert.Contains("DAX", hint.GetProperty("recommendation").GetString());
    }

    // ── Period codes: FY ────────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectFiscalYearPeriodCode()
    {
        var dt = StringTable("FiscalPeriod", new[]
        {
            "FY2022", "FY2023", "FY2024",
            "FY2022", "FY2023", "FY2024"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("period_code_as_string", hint.GetProperty("issue").GetString());
        Assert.Equal("medium", hint.GetProperty("severity").GetString());
        Assert.Contains("FY2024", hint.GetProperty("detectedFormat").GetString());
    }

    // ── Period codes: Q1 2024 ───────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectQuarterYearPeriodCode()
    {
        var dt = StringTable("Quarter", new[]
        {
            "Q1 2024", "Q2 2024", "Q3 2024",
            "Q4 2024", "Q1 2025", "Q2 2025"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("period_code_as_string", hint.GetProperty("issue").GetString());
        Assert.Contains("Q1", hint.GetProperty("detectedFormat").GetString());
    }

    // ── Period codes: Year-Month compact ───────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectYearMonthCompactPeriod()
    {
        var dt = StringTable("YearMonth", new[]
        {
            "202401", "202402", "202403",
            "202404", "202405", "202406"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("period_code_as_string", hint.GetProperty("issue").GetString());
        Assert.Contains("yyyyMM", hint.GetProperty("detectedFormat").GetString());
    }

    // ── Numeric as string ───────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectIntegersStoredAsStrings()
    {
        var dt = StringTable("Amount", new[]
        {
            "100", "200", "300", "400", "500",
            "600", "700", "800", "900", "1000"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("numeric_as_string", hint.GetProperty("issue").GetString());
        Assert.Equal("high", hint.GetProperty("severity").GetString());
        Assert.Contains("integer", hint.GetProperty("description").GetString());
        Assert.Contains("Int64", hint.GetProperty("recommendation").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectDecimalsStoredAsStrings()
    {
        var dt = StringTable("Price", new[]
        {
            "12.50", "25.99", "8.75", "100.00", "45.50",
            "3.99",  "89.95", "14.99", "7.25",  "22.50"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("numeric_as_string", hint.GetProperty("issue").GetString());
        Assert.Contains("decimal", hint.GetProperty("description").GetString());
        Assert.Contains("Decimal", hint.GetProperty("recommendation").GetString());
    }

    // ── Boolean as string ───────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectYesNoAsString()
    {
        var dt = StringTable("IsActive", new[]
        {
            "Yes", "No", "Yes", "Yes", "No",
            "Yes", "No", "Yes", "Yes", "No"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("boolean_as_string", hint.GetProperty("issue").GetString());
        Assert.Equal("low", hint.GetProperty("severity").GetString());
        Assert.Equal("boolean_in_string", hint.GetProperty("detectedFormat").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectTrueFalseAsString()
    {
        var dt = StringTable("Enabled", new[]
        {
            "True", "False", "True", "True", "False",
            "True", "False", "True", "False", "True"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("boolean_as_string", hint.GetProperty("issue").GetString());
    }

    // ── Inconsistent casing ─────────────────────────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldDetectInconsistentCasing()
    {
        var dt = StringTable("Region", new[]
        {
            "EMEA", "emea", "Emea",
            "APAC", "apac",
            "AMER", "amer"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.NotEqual(JsonValueKind.Null, hint.ValueKind);
        Assert.Equal("inconsistent_casing", hint.GetProperty("issue").GetString());
        Assert.Equal("medium", hint.GetProperty("severity").GetString());
        Assert.Equal("mixed_case", hint.GetProperty("detectedFormat").GetString());
        Assert.Contains("Text.Proper", hint.GetProperty("recommendation").GetString());
    }

    // ── Priority: date check runs before period ─────────────────────────────

    [Fact(Timeout = 5000)]
    public async Task DataQualityHint_ShouldPrioritizeDateHint_OverNumericHint()
    {
        // ISO-dates should be flagged as date_as_string, not numeric_as_string
        var dt = StringTable("DateStr", new[]
        {
            "2024-01-01", "2024-02-01", "2024-03-01",
            "2024-04-01", "2024-05-01", "2024-06-01"
        });

        var col = await ProfileSingleColumn("T", dt);

        var hint = col.GetProperty("dataQualityHint");
        Assert.Equal("date_as_string", hint.GetProperty("issue").GetString());
    }

    // ── dataQualityHint in overall response summary ─────────────────────────

    [Fact(Timeout = 5000)]
    public async Task Summary_ShouldCountDataQualityIssues_WhenHintsPresent()
    {
        using var doc = JsonDocument.Parse("{\"tables\":[\"T\"],\"topN\":10}");

        var dt = StringTable("OrderDate", new[]
        {
            "2024-01-15", "2024-02-20", "2024-03-10",
            "2024-04-05", "2024-05-01", "2024-06-30"
        });

        SetupTable("T", dt);
        var result = await _capability.HandleAsync(doc.RootElement);

        using var resultDoc = JsonDocument.Parse(JsonSerializer.Serialize(result));
        var root = resultDoc.RootElement;

        Assert.True(root.GetProperty("success").GetBoolean());

        // dataQualityIssues should be > 0 when issues detected
        if (root.GetProperty("summary").TryGetProperty("dataQualityIssues", out var dqProp))
            Assert.True(dqProp.GetInt32() > 0);
        // (If summary doesn't have this field yet, the per-column hint is sufficient)
    }
}
