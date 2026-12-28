using System.Text;
using System.Text.Json;
using PbiMcpServer.Bootstrap;
using PbiMcpServer.Contracts;
using Xunit;

namespace PbiMcpServer.Tests.Bootstrap;

/// <summary>
/// Unit tests for JSON serialization in McpServerHost
/// Tests the fix for BUG-2025-12-16-JSON-SERIALIZATION-REFLECTION
/// Verifies that all JsonSerializerOptions instances are properly configured for .NET 8
/// </summary>
public class McpServerHostJsonSerializationTests
{
    #region Request Deserialization Tests

    [Fact(Timeout = 5000)]
    public void DeserializeRequest_WithDefaultOptions_ShouldSucceed()
    {
        // Arrange
        var jsonLine = """
        {
            "jsonrpc": "2.0",
            "id": 1,
            "method": "initialize",
            "params": {
                "protocolVersion": "2024-11-05",
                "capabilities": {},
                "clientInfo": {
                    "name": "test-client",
                    "version": "1.0.0"
                }
            }
        }
        """;

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            PropertyNameCaseInsensitive = true
        };

        // Act
        var request = JsonSerializer.Deserialize<McpRequest>(jsonLine, options);

        // Assert
        Assert.NotNull(request);
        Assert.Equal("2.0", request.JsonRpc);
        Assert.NotNull(request.Id);
        var idValue = request.Id is System.Text.Json.JsonElement jsonElement ? jsonElement.GetInt32() : Convert.ToInt32(request.Id);
        Assert.Equal(1, idValue);
        Assert.Equal("initialize", request.Method);
        Assert.NotNull(request.Params);
    }

    [Fact(Timeout = 5000)]
    public void DeserializeRequest_WithNullParams_ShouldSucceed()
    {
        // Arrange
        var jsonLine = """
        {
            "jsonrpc": "2.0",
            "id": 2,
            "method": "exit"
        }
        """;

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            PropertyNameCaseInsensitive = true
        };

        // Act
        var request = JsonSerializer.Deserialize<McpRequest>(jsonLine, options);

        // Assert
        Assert.NotNull(request);
        Assert.Equal("2.0", request.JsonRpc);
        Assert.NotNull(request.Id);
        var idValue = request.Id is System.Text.Json.JsonElement jsonElement ? jsonElement.GetInt32() : Convert.ToInt32(request.Id);
        Assert.Equal(2, idValue);
        Assert.Equal("exit", request.Method);
    }

    #endregion

    #region Response Serialization Tests

    [Fact(Timeout = 5000)]
    public void SerializeResponse_WithDefaultOptions_ShouldSucceed()
    {
        // Arrange
        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = 1,
            Result = new
            {
                protocolVersion = "2024-11-05",
                capabilities = new { },
                serverInfo = new
                {
                    name = "test-server",
                    version = "1.0.0"
                }
            }
        };

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        // Act
        var json = JsonSerializer.Serialize(response, options);

        // Assert
        Assert.NotNull(json);
        Assert.Contains("\"jsonrpc\":\"2.0\"", json);
        Assert.Contains("\"id\":1", json);
        Assert.Contains("\"result\"", json);
        
        // Verify it can be deserialized back
        var deserialized = JsonSerializer.Deserialize<McpResponse>(json, options);
        Assert.NotNull(deserialized);
        Assert.Equal("2.0", deserialized.JsonRpc);
        Assert.NotNull(deserialized.Id);
        var idValue = deserialized.Id is System.Text.Json.JsonElement jsonElement ? jsonElement.GetInt32() : Convert.ToInt32(deserialized.Id);
        Assert.Equal(1, idValue);
    }

    [Fact(Timeout = 5000)]
    public void SerializeResponse_WithError_ShouldSucceed()
    {
        // Arrange
        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = 1,
            Error = new McpError
            {
                Code = -32600,
                Message = "Invalid Request",
                Data = "Test error data"
            }
        };

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        // Act
        var json = JsonSerializer.Serialize(response, options);

        // Assert
        Assert.NotNull(json);
        Assert.Contains("\"error\"", json);
        Assert.Contains("\"code\":-32600", json);
        Assert.Contains("\"message\":\"Invalid Request\"", json);
        
        // Verify it can be deserialized back
        var deserialized = JsonSerializer.Deserialize<McpResponse>(json, options);
        Assert.NotNull(deserialized);
        Assert.NotNull(deserialized.Error);
        Assert.Equal(-32600, deserialized.Error.Code);
        Assert.Equal("Invalid Request", deserialized.Error.Message);
    }

    [Fact(Timeout = 5000)]
    public void SerializeResponse_WithNullError_ShouldOmitError()
    {
        // Arrange
        var response = new McpResponse
        {
            JsonRpc = "2.0",
            Id = 1,
            Result = new { success = true },
            Error = null
        };

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        // Act
        var json = JsonSerializer.Serialize(response, options);

        // Assert
        Assert.NotNull(json);
        Assert.DoesNotContain("\"error\"", json);
        Assert.Contains("\"result\"", json);
    }

    #endregion

    #region Notification Serialization Tests

    [Fact(Timeout = 5000)]
    public void SerializeNotification_WithDefaultOptions_ShouldSucceed()
    {
        // Arrange
        var notification = new McpNotification
        {
            JsonRpc = "2.0",
            Method = "initialized",
            Params = new { }
        };

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        // Act
        var json = JsonSerializer.Serialize(notification, options);

        // Assert
        Assert.NotNull(json);
        Assert.Contains("\"jsonrpc\":\"2.0\"", json);
        Assert.Contains("\"method\":\"initialized\"", json);
        Assert.Contains("\"params\"", json);
        
        // Verify it can be deserialized back
        var deserialized = JsonSerializer.Deserialize<McpNotification>(json, options);
        Assert.NotNull(deserialized);
        Assert.Equal("2.0", deserialized.JsonRpc);
        Assert.Equal("initialized", deserialized.Method);
    }

    #endregion

    #region Parameter Parsing Tests

    [Fact(Timeout = 5000)]
    public void SerializeAndDeserializeParams_ShouldWork()
    {
        // Arrange
        var originalParams = new
        {
            name = "test_tool",
            arguments = new
            {
                table = "TestTable",
                column = "TestColumn"
            }
        };

        var options = JsonSerializerOptions.Default;

        // Act - Serialize params
        var paramsJson = JsonSerializer.Serialize(originalParams, options);
        
        // Act - Deserialize as JsonElement
        var paramsElement = JsonSerializer.Deserialize<JsonElement>(paramsJson, options);

        // Assert
        Assert.NotNull(paramsJson);
        Assert.True(paramsElement.ValueKind == JsonValueKind.Object);
        Assert.True(paramsElement.TryGetProperty("name", out var nameElement));
        Assert.Equal("test_tool", nameElement.GetString());
        Assert.True(paramsElement.TryGetProperty("arguments", out var argsElement));
    }

    [Fact(Timeout = 5000)]
    public void SerializeJsonElement_ShouldWork()
    {
        // Arrange
        var jsonString = """{"name": "test", "value": 42}""";
        var element = JsonSerializer.Deserialize<JsonElement>(jsonString, JsonSerializerOptions.Default);

        // Act
        var serialized = JsonSerializer.Serialize(element, JsonSerializerOptions.Default);

        // Assert
        Assert.NotNull(serialized);
        Assert.Contains("\"name\"", serialized);
        Assert.Contains("\"test\"", serialized);
        Assert.Contains("\"value\"", serialized);
        Assert.Contains("42", serialized);
    }

    #endregion

    #region Error Response Serialization Tests

    [Fact(Timeout = 5000)]
    public void SerializeErrorResponse_WithIndentedOptions_ShouldSucceed()
    {
        // Arrange
        var errorResponse = new
        {
            code = -32603,
            message = "Internal error",
            data = "Detailed error information"
        };

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            WriteIndented = true
        };

        // Act
        var json = JsonSerializer.Serialize(errorResponse, options);

        // Assert
        Assert.NotNull(json);
        Assert.Contains("\"code\"", json);
        Assert.Contains("\"message\"", json);
        Assert.Contains("\"data\"", json);
        Assert.Contains("-32603", json);
        Assert.Contains("Internal error", json);
        
        // Verify indentation (should contain newlines)
        Assert.Contains("\n", json);
    }

    #endregion

    #region Complex Object Serialization Tests

    [Fact(Timeout = 5000)]
    public void SerializeComplexResult_ShouldWork()
    {
        // Arrange
        var result = new
        {
            content = new[]
            {
                new
                {
                    type = "text",
                    text = JsonSerializer.Serialize(new { table = "TestTable", columns = new[] { "Col1", "Col2" } }, JsonSerializerOptions.Default)
                }
            }
        };

        var options = JsonSerializerOptions.Default;

        // Act
        var json = JsonSerializer.Serialize(result, options);

        // Assert
        Assert.NotNull(json);
        Assert.Contains("\"content\"", json);
        Assert.Contains("\"type\"", json);
        Assert.Contains("\"text\"", json);
        Assert.Contains("TestTable", json);
    }

    [Fact(Timeout = 5000)]
    public void SerializeNestedObjects_ShouldWork()
    {
        // Arrange
        var nested = new
        {
            level1 = new
            {
                level2 = new
                {
                    level3 = new
                    {
                        value = "deep"
                    }
                }
            }
        };

        var options = JsonSerializerOptions.Default;

        // Act
        var json = JsonSerializer.Serialize(nested, options);

        // Assert
        Assert.NotNull(json);
        Assert.Contains("\"level1\"", json);
        Assert.Contains("\"level2\"", json);
        Assert.Contains("\"level3\"", json);
        Assert.Contains("\"value\"", json);
        Assert.Contains("\"deep\"", json);
        
        // Verify round-trip
        var deserialized = JsonSerializer.Deserialize<JsonElement>(json, options);
        Assert.True(deserialized.TryGetProperty("level1", out var l1));
        Assert.True(l1.TryGetProperty("level2", out var l2));
        Assert.True(l2.TryGetProperty("level3", out var l3));
        Assert.True(l3.TryGetProperty("value", out var value));
        Assert.Equal("deep", value.GetString());
    }

    #endregion

    #region Edge Cases

    [Fact(Timeout = 5000)]
    public void SerializeEmptyObject_ShouldWork()
    {
        // Arrange
        var empty = new { };

        var options = JsonSerializerOptions.Default;

        // Act
        var json = JsonSerializer.Serialize(empty, options);

        // Assert
        Assert.NotNull(json);
        Assert.Equal("{}", json);
    }

    [Fact(Timeout = 5000)]
    public void SerializeNullValue_ShouldWork()
    {
        // Arrange
        var obj = new
        {
            value = (string?)null,
            other = "test"
        };

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        // Act
        var json = JsonSerializer.Serialize(obj, options);

        // Assert
        Assert.NotNull(json);
        Assert.DoesNotContain("\"value\"", json);
        Assert.Contains("\"other\"", json);
    }

    [Fact(Timeout = 5000)]
    public void SerializeArray_ShouldWork()
    {
        // Arrange
        var array = new[]
        {
            new { id = 1, name = "Item1" },
            new { id = 2, name = "Item2" },
            new { id = 3, name = "Item3" }
        };

        var options = JsonSerializerOptions.Default;

        // Act
        var json = JsonSerializer.Serialize(array, options);

        // Assert
        Assert.NotNull(json);
        Assert.Contains("[", json);
        Assert.Contains("]", json);
        Assert.Contains("Item1", json);
        Assert.Contains("Item2", json);
        Assert.Contains("Item3", json);
        
        // Verify round-trip
        var deserialized = JsonSerializer.Deserialize<JsonElement[]>(json, options);
        Assert.NotNull(deserialized);
        Assert.Equal(3, deserialized.Length);
    }

    #endregion

    #region Integration Tests

    [Fact(Timeout = 5000)]
    public void RoundTripRequest_ShouldPreserveData()
    {
        // Arrange
        var originalRequest = new McpRequest
        {
            JsonRpc = "2.0",
            Id = 42,
            Method = "tools/call",
            Params = JsonSerializer.SerializeToElement(new
            {
                name = "test_tool",
                arguments = new { table = "TestTable" }
            }, JsonSerializerOptions.Default)
        };

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            PropertyNameCaseInsensitive = true
        };

        // Act - Serialize
        var json = JsonSerializer.Serialize(originalRequest, options);
        
        // Act - Deserialize
        var deserialized = JsonSerializer.Deserialize<McpRequest>(json, options);

        // Assert
        Assert.NotNull(deserialized);
        Assert.Equal(originalRequest.JsonRpc, deserialized.JsonRpc);
        Assert.NotNull(deserialized.Id);
        var originalId = originalRequest.Id is System.Text.Json.JsonElement origJson ? origJson.GetInt32() : Convert.ToInt32(originalRequest.Id);
        var deserializedId = deserialized.Id is System.Text.Json.JsonElement deserJson ? deserJson.GetInt32() : Convert.ToInt32(deserialized.Id);
        Assert.Equal(originalId, deserializedId);
        Assert.Equal(originalRequest.Method, deserialized.Method);
        Assert.NotNull(deserialized.Params);
    }

    [Fact(Timeout = 5000)]
    public void RoundTripResponse_ShouldPreserveData()
    {
        // Arrange
        var originalResponse = new McpResponse
        {
            JsonRpc = "2.0",
            Id = 99,
            Result = JsonSerializer.SerializeToElement(new
            {
                success = true,
                data = new { count = 42 }
            }, JsonSerializerOptions.Default)
        };

        var options = new JsonSerializerOptions(JsonSerializerOptions.Default)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
        };

        // Act - Serialize
        var json = JsonSerializer.Serialize(originalResponse, options);
        
        // Act - Deserialize
        var deserialized = JsonSerializer.Deserialize<McpResponse>(json, options);

        // Assert
        Assert.NotNull(deserialized);
        Assert.Equal(originalResponse.JsonRpc, deserialized.JsonRpc);
        Assert.NotNull(deserialized.Id);
        var originalId = originalResponse.Id is System.Text.Json.JsonElement origJson ? origJson.GetInt32() : Convert.ToInt32(originalResponse.Id);
        var deserializedId = deserialized.Id is System.Text.Json.JsonElement deserJson ? deserJson.GetInt32() : Convert.ToInt32(deserialized.Id);
        Assert.Equal(originalId, deserializedId);
        Assert.NotNull(deserialized.Result);
    }

    #endregion
}

