using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using PbiMcpServer.Contracts;
using Xunit;

namespace PbiMcpServer.Tests.Contracts;

public class SidecarContractSchemaTests
{
    private static readonly JsonSerializerOptions CamelCaseJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    [SidecarContractFact]
    public void HealthResponse_matches_schema()
    {
        ValidateSchema("health-response.schema.json", new
        {
            status = "healthy",
            port = 9999,
            server = "powerbi-desktop-mcp"
        });
    }

    [SidecarContractFact]
    public void TestConnectionResponse_matches_schema()
    {
        var payload = new
        {
            connected = true,
            server = "localhost:61234",
            databases = new[] { "Model" },
            message = "Connection is active",
            error = (string?)null
        };
        ValidateSchema("test-connection-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void ConnectResponse_matches_schema()
    {
        var payload = new ConnectResponse
        {
            Success = true,
            Server = "localhost:61234",
            Databases = new List<string> { "Model" },
            Message = "Connected",
            Warning = null,
            Error = null,
            CachedWorkspaceId = "ws-1",
            CachedModelPath = "C:\\model"
        };
        ValidateSchema("connect-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void ListPortsResponse_matches_schema()
    {
        var payload = new
        {
            ports = new List<PortInfo>
            {
                new()
                {
                    Server = "localhost:61234",
                    Port = 61234,
                    Databases = new List<string> { "Model" },
                    LastModified = DateTime.UtcNow,
                    WorkspacePath = "C:\\workspace",
                    IsConnected = true
                }
            },
            count = 1
        };
        ValidateSchema("list-ports-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void ListRelationshipsResponse_matches_schema()
    {
        var payload = new
        {
            relationships = new[]
            {
                new
                {
                    name = "rel1",
                    fromTable = "Sales",
                    fromColumn = "CustomerId",
                    toTable = "Customer",
                    toColumn = "Id",
                    cardinality = "ManyToOne",
                    crossFilterDirection = "Single",
                    isActive = true,
                    toColumnIsKey = true,
                    fromColumnIsKey = false,
                    hasReferentialIntegrity = false
                }
            },
            count = 1
        };
        ValidateSchema("list-relationships-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void ListTablesResponse_matches_schema()
    {
        var payload = new
        {
            tables = new[]
            {
                new
                {
                    name = "Sales",
                    columns = 5,
                    measures = 2,
                    isCalculated = false,
                    isHidden = false,
                    type = "table",
                    description = "Fact table"
                }
            },
            count = 1
        };
        ValidateSchema("list-tables-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void ListColumnsResponse_matches_schema()
    {
        var payload = new
        {
            table = "Sales",
            columns = new[]
            {
                new
                {
                    name = "CustomerId",
                    dataType = "Int64",
                    isKey = false,
                    isCalculated = false,
                    isHidden = false,
                    sortByColumn = (string?)null,
                    description = (string?)null,
                    expression = (string?)null
                }
            },
            count = 1
        };
        ValidateSchema("list-columns-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void ListSourceTablesResponse_matches_schema()
    {
        var payload = new
        {
            sourceTables = new[]
            {
                new SourceTableReference
                {
                    Name = "sales",
                    Schema = "dbo",
                    Catalog = "warehouse",
                    SourceType = "sql",
                    FullyQualifiedName = "dbo.sales",
                    ReferencedBy = new List<string> { "Sales" },
                    ParseStatus = "success",
                    ParseConfidence = 1.0,
                    MExpressionSnippet = "Source{[Schema=\"dbo\",Item=\"sales\"]}[Data]",
                    ParseWarnings = new List<string>(),
                    Sources = new List<SourceComponent>
                    {
                        new()
                        {
                            Name = "sales",
                            Schema = "dbo",
                            Role = "primary"
                        }
                    },
                    ColumnMappings = new Dictionary<string, string> { ["customer_id"] = "CustomerId" }
                }
            },
            count = 1,
            powerBiToSourceMap = new Dictionary<string, string> { ["Sales"] = "dbo.sales" },
            calculatedTables = new[]
            {
                new CalculatedTableInfo
                {
                    Name = "CalcSales",
                    Type = "calculated",
                    DaxExpression = "SUMMARIZE(...)"
                }
            },
            summary = new { totalSourceTables = 1 }
        };
        ValidateSchema("list-source-tables-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void ListPowerQueryExpressionsResponse_matches_schema()
    {
        var payload = new
        {
            queries = new[]
            {
                new { table = "Sales", expression = "let Source = ... in Source" }
            },
            count = 1,
            executionDecision = new
            {
                usedOurServer = true,
                reason = "maxim_not_available"
            }
        };
        ValidateSchema("list-powerquery-expressions-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void RunDaxResponse_matches_schema()
    {
        var payload = new
        {
            success = true,
            query = "EVALUATE ROW(\"x\", 1)",
            columns = new[] { "x" },
            rows = new[]
            {
                new Dictionary<string, object?> { ["x"] = 1 }
            },
            rowCount = 1,
            totalRowCount = 1,
            truncated = false,
            elapsedMs = 12
        };
        ValidateSchema("run-dax-response.schema.json", payload);
    }

    [SidecarContractFact]
    public void ProfileColumnsRequest_matches_schema()
    {
        var payload = new
        {
            tables = new[] { "Sales" },
            maxDistinctValues = 100,
            maxColumnsPerTable = 50
        };
        ValidateSchema("profile-columns-request.schema.json", payload);
    }

    [SidecarContractFact]
    public void ProfileColumnsResponse_matches_schema()
    {
        var payload = new
        {
            success = true,
            tables = new object[]
            {
                new
                {
                    tableName = "Sales",
                    columns = new object[]
                    {
                        new
                        {
                            name = "Amount",
                            tomType = "double",
                            inferredType = "decimal",
                            typeMismatch = false,
                            sampledValues = new object[] { 0.0, 10.5, 999.0 },
                        },
                        new
                        {
                            name = "CreatedAt",
                            tomType = "datetime",
                            inferredType = "datetime",
                            typeMismatch = false,
                            sampledValues = new object[] { "2026-03-29T00:00:00.000Z", "2026-03-29T12:00:00.000Z" },
                        },
                        new
                        {
                            name = "Country",
                            tomType = "string",
                            inferredType = "string",
                            typeMismatch = false,
                            sampledValues = new object[] { "DE", "US", "USA" },
                            dataQualityHint = new
                            {
                                issue = "inconsistent casing",
                                severity = "low",
                                description = "Found mixed casing",
                                detectedFormat = "mixedCase",
                                sampleMatches = new[] { "USA", "usa" },
                                recommendation = "Normalize casing in source"
                            }
                        },
                        new { name = "BadCol", tomType = "string", error = "Expression error" }
                    },
                    totalColumns = 4,
                    profiledColumns = 4,
                    typeMismatches = 0
                }
            },
            summary = new
            {
                totalTables = 1,
                profiledTables = 1,
                totalColumns = 4,
                profiledColumns = 4,
                typeMismatches = 0,
                elapsedMs = 42
            }
        };
        ValidateSchema("profile-columns-response.schema.json", payload);
    }

    private static void ValidateSchema(string schemaFile, object payload)
    {
        var schemaPath = Path.Combine(SidecarContractFactAttribute.SchemaDirectory!, schemaFile);
        Assert.True(File.Exists(schemaPath), $"Schema file not found: {schemaPath}");

        var schema = JsonSchema.FromText(File.ReadAllText(schemaPath));
        var json = JsonSerializer.Serialize(payload, CamelCaseJsonOptions);
        var instance = JsonNode.Parse(json);
        Assert.NotNull(instance);

        var result = schema.Evaluate(instance!, new EvaluationOptions
        {
            OutputFormat = OutputFormat.List
        });

        Assert.True(result.IsValid, $"Schema validation failed for {schemaFile}: {result}");
    }
}
