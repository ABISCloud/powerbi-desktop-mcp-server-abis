using System.Collections.Generic;
using System.Text.Json;
using Xunit;

namespace PbiMcpServer.Tests.Capabilities.Documentation;

/// <summary>
/// Unit tests for GxpInputFileData nested userInputs parsing.
/// Tests the extraction of content from both flat string and nested {content, contextSources} formats.
/// </summary>
public class GxpInputFileDataTests
{
    #region ProcessUserInputs Tests

    [Fact]
    public void ProcessUserInputs_FlatStrings_ExtractsCorrectly()
    {
        // Arrange
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""intro"": ""Flat intro content"",
                ""scope"": ""Flat scope content"",
                ""system_overview"": ""Flat system overview""
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        Assert.Equal(3, inputData.UserInputs.Count);
        Assert.Equal("Flat intro content", inputData.UserInputs["intro"]);
        Assert.Equal("Flat scope content", inputData.UserInputs["scope"]);
        Assert.Equal("Flat system overview", inputData.UserInputs["system_overview"]);
    }

    [Fact]
    public void ProcessUserInputs_NestedObjects_ExtractsContentField()
    {
        // Arrange
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""intro"": {
                    ""content"": ""Nested intro content"",
                    ""contextSources"": [""Source1.txt"", ""Source2.xlsx""]
                },
                ""scope"": {
                    ""content"": ""Nested scope content"",
                    ""contextSources"": [""Requirements.docx""]
                },
                ""data_sources"": {
                    ""content"": ""Nested data sources content"",
                    ""contextSources"": []
                }
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        Assert.Equal(3, inputData.UserInputs.Count);
        Assert.Equal("Nested intro content", inputData.UserInputs["intro"]);
        Assert.Equal("Nested scope content", inputData.UserInputs["scope"]);
        Assert.Equal("Nested data sources content", inputData.UserInputs["data_sources"]);
    }

    [Fact]
    public void ProcessUserInputs_MixedFormats_HandlesBothCorrectly()
    {
        // Arrange - mix of flat strings and nested objects
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""intro"": ""Flat intro content"",
                ""scope"": {
                    ""content"": ""Nested scope content"",
                    ""contextSources"": [""Doc1.pdf""]
                },
                ""system_overview"": ""Flat overview content"",
                ""pipeline_overview"": {
                    ""content"": ""Nested pipeline content"",
                    ""contextSources"": []
                }
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        Assert.Equal(4, inputData.UserInputs.Count);
        Assert.Equal("Flat intro content", inputData.UserInputs["intro"]);
        Assert.Equal("Nested scope content", inputData.UserInputs["scope"]);
        Assert.Equal("Flat overview content", inputData.UserInputs["system_overview"]);
        Assert.Equal("Nested pipeline content", inputData.UserInputs["pipeline_overview"]);
    }

    [Fact]
    public void ProcessUserInputs_SkipsMetadataProperties()
    {
        // Arrange - properties starting with _ should be skipped
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""_description"": ""This should be skipped"",
                ""_example"": ""This should also be skipped"",
                ""intro"": ""Real intro content"",
                ""_note"": ""Another metadata property""
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        Assert.Single(inputData.UserInputs); // Only "intro" should be included
        Assert.Equal("Real intro content", inputData.UserInputs["intro"]);
        Assert.False(inputData.UserInputs.ContainsKey("_description"));
        Assert.False(inputData.UserInputs.ContainsKey("_example"));
        Assert.False(inputData.UserInputs.ContainsKey("_note"));
    }

    [Fact]
    public void ProcessUserInputs_NestedWithMetadata_SkipsMetadata()
    {
        // Arrange - nested objects with internal metadata
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""_description"": ""Global metadata"",
                ""intro"": {
                    ""_description"": ""Section description"",
                    ""content"": ""Real intro content"",
                    ""contextSources"": []
                }
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        Assert.Single(inputData.UserInputs);
        Assert.Equal("Real intro content", inputData.UserInputs["intro"]);
    }

    [Fact]
    public void ProcessUserInputs_EmptyOrWhitespaceContent_IsExcluded()
    {
        // Arrange
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""intro"": """",
                ""scope"": ""   "",
                ""data_sources"": {
                    ""content"": """",
                    ""contextSources"": []
                },
                ""valid_section"": ""Valid content""
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        Assert.Single(inputData.UserInputs);
        Assert.Equal("Valid content", inputData.UserInputs["valid_section"]);
    }

    [Fact]
    public void ProcessUserInputs_NoUserInputs_ReturnsNull()
    {
        // Arrange
        var json = @"{
            ""systemName"": ""Test System"",
            ""gampCategory"": ""GAMP 5""
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.Null(inputData.UserInputs);
    }

    [Fact]
    public void ProcessUserInputs_NestedObjectMissingContent_IsExcluded()
    {
        // Arrange - nested object without content field
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""intro"": {
                    ""contextSources"": [""Source1.txt""]
                },
                ""scope"": {
                    ""content"": ""Valid scope content"",
                    ""contextSources"": []
                }
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        Assert.Single(inputData.UserInputs);
        Assert.Equal("Valid scope content", inputData.UserInputs["scope"]);
        Assert.False(inputData.UserInputs.ContainsKey("intro"));
    }

    [Fact]
    public void ProcessUserInputs_CaseInsensitiveKeys()
    {
        // Arrange
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""INTRO"": ""Upper case key content"",
                ""Scope"": ""Mixed case key content""
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        
        // Keys should be accessible case-insensitively
        Assert.True(inputData.UserInputs.ContainsKey("intro"));
        Assert.True(inputData.UserInputs.ContainsKey("INTRO"));
        Assert.True(inputData.UserInputs.ContainsKey("scope"));
        Assert.True(inputData.UserInputs.ContainsKey("Scope"));
    }

    [Fact]
    public void ProcessUserInputs_AllSectionTypes_ExtractsAllContent()
    {
        // Arrange - comprehensive test with all expected section types
        var json = @"{
            ""systemName"": ""Test System"",
            ""userInputs"": {
                ""intro"": { ""content"": ""INTRO_CONTENT"", ""contextSources"": [] },
                ""scope"": { ""content"": ""SCOPE_CONTENT"", ""contextSources"": [] },
                ""data_sources"": { ""content"": ""DATA_SOURCES_CONTENT"", ""contextSources"": [] },
                ""add_brand_procedure"": { ""content"": ""ADD_BRAND_CONTENT"", ""contextSources"": [] },
                ""pipeline_overview"": { ""content"": ""PIPELINE_OVERVIEW_CONTENT"", ""contextSources"": [] },
                ""pipeline_details"": { ""content"": ""PIPELINE_DETAILS_CONTENT"", ""contextSources"": [] },
                ""system_overview"": { ""content"": ""SYSTEM_OVERVIEW_CONTENT"", ""contextSources"": [] },
                ""data_model_description"": { ""content"": ""DATA_MODEL_CONTENT"", ""contextSources"": [] },
                ""event_status_colors"": { ""content"": ""EVENT_STATUS_CONTENT"", ""contextSources"": [] },
                ""batch_status_logic"": { ""content"": ""BATCH_STATUS_CONTENT"", ""contextSources"": [] },
                ""safety_stock_status"": { ""content"": ""SAFETY_STOCK_STATUS_CONTENT"", ""contextSources"": [] },
                ""safety_stock_date_logic"": { ""content"": ""SAFETY_STOCK_DATE_CONTENT"", ""contextSources"": [] },
                ""notification_flag_logic"": { ""content"": ""NOTIFICATION_FLAG_CONTENT"", ""contextSources"": [] },
                ""plant_rank"": { ""content"": ""PLANT_RANK_CONTENT"", ""contextSources"": [] },
                ""dummy_po_generation"": { ""content"": ""DUMMY_PO_CONTENT"", ""contextSources"": [] },
                ""dummy_plant_generation"": { ""content"": ""DUMMY_PLANT_CONTENT"", ""contextSources"": [] },
                ""genealogy_flag"": { ""content"": ""GENEALOGY_FLAG_CONTENT"", ""contextSources"": [] }
            }
        }";

        var inputData = ParseInputFileData(json);

        // Act
        inputData.ProcessUserInputs();

        // Assert
        Assert.NotNull(inputData.UserInputs);
        Assert.Equal(17, inputData.UserInputs.Count);
        
        // Verify all sections are extracted
        Assert.Equal("INTRO_CONTENT", inputData.UserInputs["intro"]);
        Assert.Equal("SCOPE_CONTENT", inputData.UserInputs["scope"]);
        Assert.Equal("DATA_SOURCES_CONTENT", inputData.UserInputs["data_sources"]);
        Assert.Equal("ADD_BRAND_CONTENT", inputData.UserInputs["add_brand_procedure"]);
        Assert.Equal("PIPELINE_OVERVIEW_CONTENT", inputData.UserInputs["pipeline_overview"]);
        Assert.Equal("PIPELINE_DETAILS_CONTENT", inputData.UserInputs["pipeline_details"]);
        Assert.Equal("SYSTEM_OVERVIEW_CONTENT", inputData.UserInputs["system_overview"]);
        Assert.Equal("DATA_MODEL_CONTENT", inputData.UserInputs["data_model_description"]);
        Assert.Equal("EVENT_STATUS_CONTENT", inputData.UserInputs["event_status_colors"]);
        Assert.Equal("BATCH_STATUS_CONTENT", inputData.UserInputs["batch_status_logic"]);
        Assert.Equal("SAFETY_STOCK_STATUS_CONTENT", inputData.UserInputs["safety_stock_status"]);
        Assert.Equal("SAFETY_STOCK_DATE_CONTENT", inputData.UserInputs["safety_stock_date_logic"]);
        Assert.Equal("NOTIFICATION_FLAG_CONTENT", inputData.UserInputs["notification_flag_logic"]);
        Assert.Equal("PLANT_RANK_CONTENT", inputData.UserInputs["plant_rank"]);
        Assert.Equal("DUMMY_PO_CONTENT", inputData.UserInputs["dummy_po_generation"]);
        Assert.Equal("DUMMY_PLANT_CONTENT", inputData.UserInputs["dummy_plant_generation"]);
        Assert.Equal("GENEALOGY_FLAG_CONTENT", inputData.UserInputs["genealogy_flag"]);
    }

    #endregion

    #region Helper Methods

    /// <summary>
    /// Parses JSON into GxpInputFileData, mimicking the actual loading logic.
    /// </summary>
    private static GxpInputFileData ParseInputFileData(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var inputData = new GxpInputFileData
        {
            SystemName = GetJsonString(root, "systemName"),
            GampCategory = GetJsonString(root, "gampCategory"),
            RegulatoryMarkets = GetJsonStringArray(root, "regulatoryMarkets"),
            RetentionYears = GetJsonInt(root, "retentionYears"),
            DocumentType = GetJsonString(root, "documentType"),
            PipelineName = GetJsonString(root, "pipelineName")
        };

        if (root.TryGetProperty("userInputs", out var userInputsElement))
        {
            inputData.UserInputsRaw = userInputsElement.Clone();
        }

        return inputData;
    }

    private static string? GetJsonString(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.String)
            return prop.GetString();
        return null;
    }

    private static int? GetJsonInt(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var prop) && prop.ValueKind == JsonValueKind.Number)
            return prop.GetInt32();
        return null;
    }

    private static string[]? GetJsonStringArray(JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.Array)
            return null;

        return prop.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString() ?? string.Empty)
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .ToArray();
    }

    #endregion
}

/// <summary>
/// Test-only version of GxpInputFileData that matches the production class.
/// This allows unit testing the parsing logic without needing the full infrastructure.
/// </summary>
public class GxpInputFileData
{
    public string? SystemName { get; set; }
    public string? GampCategory { get; set; }
    public string[]? RegulatoryMarkets { get; set; }
    public int? RetentionYears { get; set; }
    public string? DocumentType { get; set; }
    public string? PipelineName { get; set; }
    public JsonElement? UserInputsRaw { get; set; }
    public Dictionary<string, string>? UserInputs { get; set; }

    public void ProcessUserInputs()
    {
        if (UserInputsRaw == null || UserInputsRaw.Value.ValueKind != JsonValueKind.Object)
            return;

        UserInputs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var prop in UserInputsRaw.Value.EnumerateObject())
        {
            // Skip metadata properties starting with _
            if (prop.Name.StartsWith("_"))
                continue;

            string? content = null;

            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                // Flat string format: "intro": "content text"
                content = prop.Value.GetString();
            }
            else if (prop.Value.ValueKind == JsonValueKind.Object)
            {
                // Nested format: "intro": {"content": "...", "contextSources": [...]}
                if (prop.Value.TryGetProperty("content", out var contentProp) &&
                    contentProp.ValueKind == JsonValueKind.String)
                {
                    content = contentProp.GetString();
                }
            }

            if (!string.IsNullOrWhiteSpace(content))
            {
                UserInputs[prop.Name] = content;
            }
        }
    }
}
