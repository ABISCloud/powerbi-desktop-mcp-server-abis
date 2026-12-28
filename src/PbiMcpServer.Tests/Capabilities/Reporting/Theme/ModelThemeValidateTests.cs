using System.Text.Json;
using PbiMcpServer.Capabilities.Reporting.Theme;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Reporting.Theme;

public class ModelThemeValidateTests
{
    private const string InvalidThemeJson = """
    {
      "name": "AXA KUBUS KUZU Dashboard",
      "description": "Not allowed by schema",
      "textClasses": {
        "subTitle": {
          "fontFamily": "Source Sans 3",
          "fontSize": 10,
          "fontColor": "#999999"
        }
      },
      "visualStyles": {
        "*": {
          "*": {
            "title": [
              {
                "fontFamily": "Source Sans 3",
                "fontColor": { "solid": { "color": "#00008F" } }
              }
            ]
          }
        },
        "page": {
          "*": {
            "wallpaper": [
              {
                "color": { "solid": { "color": "#E2EFFF" } },
                "transparency": 85
              }
            ]
          }
        },
        "tableEx": {
          "*": {
            "values": [
              {
                "backColor": { "solid": { "color": "#FFFFFF" } },
                "backColorAlternate": { "solid": { "color": "#E2EFFF" } }
              }
            ]
          }
        }
      }
    }
    """;

    private static JsonElement ParseResult(object? result) =>
        JsonDocument.Parse(JsonSerializer.Serialize(result)).RootElement;

    [Fact]
    public void Name_IsCorrect()
    {
        Assert.Equal("model.themeValidate", new ModelThemeValidate().Name);
    }

    [Fact(Timeout = 5000)]
    public async Task MinimalValidTheme_IsAccepted()
    {
        var capability = new ModelThemeValidate();
        var parameters = JsonSerializer.SerializeToElement(new
        {
            theme = new
            {
                name = "Valid Theme"
            }
        });

        var result = ParseResult(await capability.HandleAsync(parameters));

        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.True(result.GetProperty("valid").GetBoolean());
        Assert.Equal(0, result.GetProperty("errorCount").GetInt32());
        Assert.Equal("2.153", result.GetProperty("schemaVersion").GetString());
    }

    [Fact(Timeout = 5000)]
    public async Task InvalidAxaTheme_ReportsExpectedViolations()
    {
        var capability = new ModelThemeValidate();
        var parameters = JsonSerializer.SerializeToElement(new { themeJson = InvalidThemeJson });
        var result = ParseResult(await capability.HandleAsync(parameters));

        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.False(result.GetProperty("valid").GetBoolean());
        Assert.True(result.GetProperty("errorCount").GetInt32() > 0);

        var errors = result.GetProperty("errors").EnumerateArray().ToList();
        Assert.Contains(errors, e => ContainsAny(e, "description"));
        Assert.Contains(errors, e => ContainsAny(e, "subTitle"));
        Assert.Contains(errors, e => ContainsAny(e, "fontFamily", "fontColor"));
        Assert.Contains(errors, e => ContainsAny(e, "backColor", "backColorAlternate", "fill syntax", "solid"));
        Assert.Contains(errors, e => ContainsAny(e, "/visualStyles/*", "visualstyles", "'*'"));
    }

    [Fact(Timeout = 5000)]
    public async Task InlineAndPathValidation_ReturnSameErrorCount()
    {
        var capability = new ModelThemeValidate();
        var inlineParameters = JsonSerializer.SerializeToElement(new { themeJson = InvalidThemeJson });
        var inlineResult = ParseResult(await capability.HandleAsync(inlineParameters));

        var tempFile = Path.Combine(Path.GetTempPath(), $"theme-{Guid.NewGuid():N}.json");
        try
        {
            await File.WriteAllTextAsync(tempFile, InvalidThemeJson);
            var fileParameters = JsonSerializer.SerializeToElement(new { themePath = tempFile });
            var fileResult = ParseResult(await capability.HandleAsync(fileParameters));

            Assert.False(inlineResult.GetProperty("valid").GetBoolean());
            Assert.False(fileResult.GetProperty("valid").GetBoolean());
            Assert.Equal(
                inlineResult.GetProperty("errorCount").GetInt32(),
                fileResult.GetProperty("errorCount").GetInt32());
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    /// <summary>
    /// Reproduces the exact theme that caused a 4-minute timeout via the sidecar tool.
    /// FastStructuralCheck must return in well under 5 seconds because it never calls into
    /// the expensive JSON-Schema evaluator.
    /// </summary>
    [Fact(Timeout = 5000)]
    public async Task AxaProductionTheme_FastCheckCatchesWildcardWithoutTimeout()
    {
        const string axaThemeJson = """
        {
          "name": "AXA KUBUS KUZU Dashboard",
          "dataColors": ["#00008F","#6574F8","#FF1721","#74BDE8","#58C645","#FF9C62","#A30245","#0F717F","#614FE8"],
          "good": "#58C645", "bad": "#FF1721", "neutral": "#999999",
          "maximum": "#00008F", "center": "#E2EFFF", "minimum": "#FFFFFF",
          "background": "#FFFFFF", "foreground": "#0E0E0E", "tableAccent": "#00008F",
          "textClasses": {
            "callout": { "fontFace": "Source Sans 3", "fontSize": 28, "color": "#00008F" },
            "title":   { "fontFace": "Source Sans 3", "fontSize": 16, "fontWeight": "600", "color": "#00008F" },
            "header":  { "fontFace": "Source Sans 3", "fontSize": 12, "fontWeight": "600", "color": "#0E0E0E" },
            "label":   { "fontFace": "Source Sans 3", "fontSize": 10, "color": "#999999" }
          },
          "visualStyles": {
            "*": {
              "*": {
                "background": [{ "color": { "solid": { "color": "#FFFFFF" } }, "transparency": 0 }],
                "border": [{ "color": { "solid": { "color": "#E6E6E6" } }, "width": 1, "radius": 4 }],
                "title": [{
                  "fontFamily": "Source Sans 3",
                  "fontSize": 12,
                  "fontColor": { "solid": { "color": "#00008F" } },
                  "fontWeight": "600",
                  "alignment": "left"
                }],
                "subTitle": [{
                  "fontFamily": "Source Sans 3",
                  "fontSize": 10,
                  "fontColor": { "solid": { "color": "#999999" } }
                }]
              }
            }
          }
        }
        """;

        var capability = new ModelThemeValidate();
        var parameters = JsonSerializer.SerializeToElement(new { themeJson = axaThemeJson });
        var result = ParseResult(await capability.HandleAsync(parameters));

        // Must return quickly (within 5 s) and must report the wildcard error.
        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.False(result.GetProperty("valid").GetBoolean());

        var errors = result.GetProperty("errors").EnumerateArray().ToList();
        Assert.Contains(errors, e => ContainsAny(e, "/visualStyles/*", "'*' is not a valid visualStyles key"));
        Assert.Contains(errors, e => ContainsAny(e, "fontFamily"));
        Assert.Contains(errors, e => ContainsAny(e, "fontColor"));
    }

    [Fact(Timeout = 5000)]
    public async Task MissingInput_ReturnsExplicitError()
    {
        var capability = new ModelThemeValidate();
        var parameters = JsonSerializer.SerializeToElement(new { });

        var result = ParseResult(await capability.HandleAsync(parameters));

        Assert.False(result.GetProperty("success").GetBoolean());
        Assert.Equal(
            "Provide one of: themePath, theme_path, theme (object), or themeJson (string).",
            result.GetProperty("error").GetString());
    }

    private static bool ContainsAny(JsonElement error, params string[] probes)
    {
        var message = error.TryGetProperty("message", out var messageEl) ? messageEl.GetString() ?? string.Empty : string.Empty;
        var path = error.TryGetProperty("path", out var pathEl) ? pathEl.GetString() ?? string.Empty : string.Empty;
        var hint = error.TryGetProperty("hint", out var hintEl) ? hintEl.GetString() ?? string.Empty : string.Empty;
        var merged = $"{path} {message} {hint}";

        return probes.Any(p => merged.Contains(p, StringComparison.OrdinalIgnoreCase));
    }
}
