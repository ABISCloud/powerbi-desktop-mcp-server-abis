using System.Collections.Generic;

namespace PbiMcpServer.Services.Metadata;

public class ToolMetadataService
{
    public object? GetToolDefinition(string capabilityName)
    {
        return capabilityName switch
        {
            "model.listPorts" => new
            {
                name = "list_ports",
                description = "Discover all active Power BI Desktop workspaces and their Analysis Services ports.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.connect" => new
            {
                name = "connect_model",
                description = "[DEPRECATED: use pbi_connect] Connects the MCP server to a Power BI Desktop model. If server parameter is omitted, checks existing connection and auto-reconnects if needed.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        server = new
                        {
                            type = "string",
                            description = "Server address in format 'localhost:PORT' or just the port number (e.g., '63473'). If omitted, auto-discovers and reconnects."
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.testConnection" => new
            {
                name = "test_connection",
                description = "[DEPRECATED: use pbi_connect] Tests the connection to Power BI Desktop Analysis Services instance. Returns connection status and details.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.info" => new
            {
                name = "model_info",
                description = "[DEPRECATED: use pbi_connect] Returns current connection state.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "pbi.connect" => new
            {
                name = "pbi_connect",
                description = "Unified pre-flight connect tool replacing connect_model/test_connection/model_info with compatibility, locale, and schema-state gates.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        port = new { type = "string", description = "Optional port of a Power BI Desktop instance on this machine, for example \"51234\" or \"localhost:51234\". Remote servers are not accepted. Omit to auto-discover." },
                        modelName = new { type = "string", description = "Optional model name filter when multiple instances are open." }
                    },
                    required = Array.Empty<string>()
                }
            },
            "pbi.read" => new
            {
                name = "pbi_read",
                description = "Unified read tool replacing list_* / model_health / run_dmv / partition_get / get_powerquery_expression.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        scope = new
                        {
                            type = "string",
                            @enum = new[] { "all", "tables", "columns", "relationships", "measures", "m_expression", "health", "raw_dmv" }
                        },
                        filter = new
                        {
                            type = "object",
                            properties = new
                            {
                                table = new { type = "string" },
                                name = new { type = "string" },
                                namePattern = new { type = "string" }
                            }
                        },
                        dmvPreset = new { type = "string", description = "DMV preset for scope raw_dmv." }
                    },
                    required = new[] { "scope" }
                }
            },
            "pbi.writeTable" => new
            {
                name = "pbi_write_table",
                description = "Unified table write tool (upsert/delete/rename). On create, columns are inferred from the M expression (Table.TransformColumnTypes etc.) or taken from the explicit 'columns' argument — provide 'columns' whenever the M expression carries no inferable schema, because the AS engine never infers columns from M outside Desktop's own Close & Apply. process defaults to false — the table schema is registered immediately but data is NOT loaded. After upsert, call model_refresh to populate data. Pass process:true only for small tables where a synchronous load is acceptable.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        name = new { type = "string" },
                        action = new { type = "string", @enum = new[] { "upsert", "delete", "rename" } },
                        mExpression = new { type = "string" },
                        columns = new
                        {
                            type = "array",
                            description = "Explicit column definitions for table creation: { name, dataType, sourceColumn? }. dataType: Int64 | Double | Decimal | String | DateTime | Boolean (M type names like 'Int64.Type' also accepted). sourceColumn defaults to name and must match the M output column. Overrides M-based inference when provided.",
                            items = new
                            {
                                type = "object",
                                properties = new
                                {
                                    name = new { type = "string" },
                                    dataType = new { type = "string" },
                                    sourceColumn = new { type = "string" }
                                },
                                required = new[] { "name", "dataType" }
                            }
                        },
                        description = new { type = "string" },
                        isHidden = new { type = "boolean" },
                        process = new { type = "boolean" },
                        newName = new { type = "string" },
                        validation = new
                        {
                            type = "object",
                            properties = new
                            {
                                skipMValidator = new { type = "boolean" },
                                allowFactDimRefs = new { type = "boolean" }
                            }
                        }
                    },
                    required = new[] { "name", "action" }
                }
            },
            "pbi.writeMeasure" => new
            {
                name = "pbi_write_measure",
                description = "Unified idempotent measure upsert replacing measure_create/measure_update/batch_write measure operations.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        // Deliberately a plain, single-type array schema: live testing (see
                        // MCP_LIVE_MODEL_AUDIT.md, C1) proved that MCP clients stringify this argument
                        // into JSON text when the schema is a type-union ("type": [..] or anyOf), while
                        // plain-array parameters on other tools always arrive as native arrays. The
                        // handler still accepts a bare object and a JSON-encoded string as fallbacks.
                        measures = new
                        {
                            type = "array",
                            description = "Array of measure objects: { table, name, expression, formatString?, displayFolder?, description?, isHidden? }. A single bare object is also accepted.",
                            items = new
                            {
                                type = "object",
                                properties = new
                                {
                                    table = new { type = "string", description = "Table that hosts the measure" },
                                    name = new { type = "string", description = "Measure name" },
                                    expression = new { type = "string", description = "DAX expression" },
                                    formatString = new { type = "string" },
                                    displayFolder = new { type = "string" },
                                    description = new { type = "string" },
                                    isHidden = new { type = "boolean" }
                                },
                                required = new[] { "table", "name", "expression" }
                            }
                        },
                        mode = new { type = "string", @enum = new[] { "upsert", "create_only", "update_only" } },
                        validation = new
                        {
                            type = "object",
                            properties = new
                            {
                                skipDaxValidator = new { type = "boolean" },
                                requireDescriptionMinLen = new { type = "integer" },
                                requireFormatString = new { type = "boolean" },
                                requireDisplayFolder = new { type = "boolean" }
                            }
                        }
                    },
                    required = new[] { "measures" }
                }
            },
            "pbi.writeRelationship" => new
            {
                name = "pbi_write_relationship",
                description = "Unified relationship upsert replacing relationship_create and relationship batch variants.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        // Plain single-type array on purpose -- see the note on pbi_write_measure's
                        // "measures" schema (type-unions make MCP clients stringify the value).
                        relationships = new
                        {
                            type = "array",
                            description = "Array of relationship objects: { fromTable, fromColumn, toTable, toColumn, cardinality?, crossFilterDirection?, isActive? }. A single bare object is also accepted.",
                            items = new
                            {
                                type = "object",
                                properties = new
                                {
                                    fromTable = new { type = "string" },
                                    fromColumn = new { type = "string" },
                                    toTable = new { type = "string" },
                                    toColumn = new { type = "string" },
                                    cardinality = new { type = "string", description = "ManyToOne (default) | OneToOne | ManyToMany" },
                                    crossFilterDirection = new { type = "string", description = "Single (default) | Both" },
                                    isActive = new { type = "boolean" }
                                },
                                required = new[] { "fromTable", "fromColumn", "toTable", "toColumn" }
                            }
                        },
                        mode = new { type = "string", @enum = new[] { "upsert", "create_only" } }
                    },
                    required = new[] { "relationships" }
                }
            },
            "model.listCapabilities" => new
            {
                name = "list_capabilities",
                description = "Returns a comprehensive, user-friendly list of all available MCP capabilities organized by category. Helps users explore and discover what operations are available.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        category = new
                        {
                            type = "string",
                            description = "Filter by category: 'model', 'report', 'write', 'analysis', 'powerquery', 'connection', 'other', or 'all' (default: 'all')",
                            @enum = new[] { "model", "report", "write", "analysis", "powerquery", "connection", "other", "all" }
                        },
                        status = new
                        {
                            type = "string",
                            description = "Filter by status: 'implemented', 'planned', 'deprecated', 'alpha', or 'all' (default: 'all')",
                            @enum = new[] { "implemented", "planned", "deprecated", "alpha", "all" }
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.listTables" => new
            {
                name = "list_tables",
                description = "[DEPRECATED: use pbi_read scope:'tables'] Returns metadata for all tables in the connected Power BI model.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.listColumns" => new
            {
                name = "list_columns",
                description = "[DEPRECATED: use pbi_read scope:'columns'] Lists columns for a given table.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new
                        {
                            type = "string",
                            description = "Name of the table to list columns for"
                        }
                    },
                    required = new string[] { "table" }
                }
            },
            "model.listMeasures" => new
            {
                name = "list_measures",
                description = "[DEPRECATED: use pbi_read scope:'measures'] Returns measures from the connected Power BI model with pagination and optional expression payloads.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        includeExpressions = new
                        {
                            type = "boolean",
                            description = "Include full DAX expression text for each measure (default: false).",
                            @default = false
                        },
                        tableFilter = new
                        {
                            type = "string",
                            description = "Optional case-insensitive table name filter."
                        },
                        offset = new
                        {
                            type = "integer",
                            description = "Pagination offset (default: 0).",
                            @default = 0,
                            minimum = 0
                        },
                        limit = new
                        {
                            type = "integer",
                            description = "Maximum measures to return (default: 500, max: 5000).",
                            @default = 500,
                            minimum = 1,
                            maximum = 5000
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.getMeasure" => new
            {
                name = "get_measure",
                description = "Returns the full definition of a single measure.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        name = new
                        {
                            type = "string",
                            description = "Name of the measure"
                        },
                        table = new
                        {
                            type = "string",
                            description = "Name of the table containing the measure (optional, searches all tables if not provided)"
                        }
                    },
                    required = new string[] { "name" }
                }
            },
            "model.listRelationships" => new
            {
                name = "list_relationships",
                description = "Returns all model relationships with full metadata including cross-filter direction.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.getDescriptions" => new
            {
                name = "get_descriptions",
                description = "Retrieves descriptions for tables, columns, and measures.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.getFormatStrings" => new
            {
                name = "get_format_strings",
                description = "Retrieves formatting metadata for measures and columns.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.getDisplayFolders" => new
            {
                name = "get_display_folders",
                description = "Returns the entire display folder tree from the model.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.listPowerQueryExpressions" => new
            {
                name = "list_powerquery_expressions",
                description = "Returns all Power Query (M) expressions from the model.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.listSourceTables" => new
            {
                name = "list_source_tables",
                description = "Returns distinct source tables extracted from Power Query M expressions, with Power BI to source mapping.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        includeMExpressionSnippet = new
                        {
                            type = "boolean",
                            description = "Include matched M expression snippet for debugging."
                        },
                        includeCalculatedTables = new
                        {
                            type = "boolean",
                            description = "Include calculated and measure-group tables with no external source."
                        },
                        includeColumnMappings = new
                        {
                            type = "boolean",
                            description = "Include column rename mappings when detected in M expressions."
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.getPowerQueryExpression" => new
            {
                name = "get_powerquery_expression",
                description = "[DEPRECATED: use pbi_read scope:'m_expression'] Returns M expression for a specific table.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new
                        {
                            type = "string",
                            description = "Name of the table to get M expression for"
                        }
                    },
                    required = new[] { "table" }
                }
            },
            "model.validateExpression" => new
            {
                name = "validate_expression",
                description = "Validates DAX, Power Query M, or DBML expressions with optional feedback. Keywords: validate dax powerquery m expression syntax",
                inputSchema = new
                {
                    type = "object",
                    required = new[] { "expression" },
                    properties = new
                    {
                        expression = new { type = "string", description = "Expression to validate." },
                        type = new { type = "string", description = "dax | powerquery | dbml (auto-detected if omitted)" },
                        dax_type = new { type = "string", description = "For DAX only: measure | column | table" },
                        include_feedback = new { type = "boolean", description = "Include suggestions and warnings (default true)" }
                    }
                }
            },
            "model.updatePowerQueryExpression" => new
            {
                name = "update_powerquery_expression",
                description = "[DEPRECATED: use pbi_write_table action:'upsert'] Updates M expression for an existing Power Query table. IMPORTANT: Call 'abis_read_rules' first to load compliance rules - the server will automatically validate against them.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new
                        {
                            type = "string",
                            description = "Name of the table to update"
                        },
                        expression = new
                        {
                            type = "string",
                            description = "New M expression"
                        },
                        validateExpression = new
                        {
                            type = "boolean",
                            description = "Validate M syntax before update"
                        }
                    },
                    required = new[] { "table", "expression" }
                }
            },
            "model.deletePowerQueryTable" => new
            {
                name = "delete_powerquery_table",
                description = "[DEPRECATED: use pbi_write_table action:'delete'] Deletes a Power Query M table from the model.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new
                        {
                            type = "string",
                            description = "Name of the table to delete"
                        },
                        confirm = new
                        {
                            type = "boolean",
                            description = "Optional: Safety confirmation flag"
                        }
                    },
                    required = new[] { "table" }
                }
            },
            "model.validateDbml" => new
            {
                name = "validate_dbml",
                description = "⚠️ DEPRECATED: Use 'abis_core_validate_dbml' (via validate_expression) from ABIS Core MCP instead. This tool is maintained for backward compatibility but will be removed in a future version. | Validates DBML (Database Markup Language) format syntax. Checks for proper table definitions, column syntax, relationship syntax, and quote balance.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        dbml = new
                        {
                            type = "string",
                            description = "The DBML content to validate"
                        },
                        workspaceId = new
                        {
                            type = "string",
                            description = "ABIS workspace UUID. Auto-resolved from active ABIS Desktop workspace if omitted."
                        },
                        graphId = new
                        {
                            type = "string",
                            description = "ABIS graph UUID. Auto-resolved from active ABIS Desktop workspace if omitted."
                        }
                    },
                    required = new string[] { "dbml" }
                }
            },
            "model.validateDax" => new
            {
                name = "validate_dax",
                description = "Validates DAX expressions using Microsoft's TOM (Tabular Object Model) parser and ABIS workspace rules. IMPORTANT: Call 'abis_read_rules' first to load compliance rules - the server will automatically validate against them. Falls back to syntactic validation if model is not connected.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        expression = new
                        {
                            type = "string",
                            description = "The DAX expression to validate"
                        },
                        type = new
                        {
                            type = "string",
                            description = "Type of validation: 'measure', 'calculatedcolumn' (or 'column'), or 'tableexpression' (or 'table'). Auto-detected if expression starts with EVALUATE, DATATABLE, ADDCOLUMNS, or CALENDAR.",
                            @enum = new[] { "measure", "calculatedcolumn", "column", "tableexpression", "table" }
                        }
                        // Note: abisRules parameter removed - rules are auto-loaded via abis_read_rules into server context
                    },
                    required = new string[] { "expression" }
                }
            },
            "model.preOptimizationHealthCheck" => new
            {
                name = "pre_optimization_health_check",
                description = "Validates model health before Power Query optimization (R13). Checks broken DAX, placeholders, and relationship completeness.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.generateOptimizationPlan" => new
            {
                name = "generate_optimization_plan",
                description = "Generates a safe SelectColumns optimization plan (R15) including FK preservation (R8) and mandatory refresh (R12/R21).",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new
                        {
                            type = "string",
                            description = "Target table name for optimization."
                        },
                        keepColumns = new
                        {
                            type = "array",
                            description = "Optional list of columns to keep (FK columns are auto-added first).",
                            items = new { type = "string" }
                        }
                    },
                    required = new[] { "table" }
                }
            },
            "model.getExpressionFeedback" => new
            {
                name = "get_expression_feedback",
                description = "Provides detailed validation feedback for DAX and Power Query expressions. Designed to help agent clients refine their approaches based on TOM validation errors. Returns structured feedback including error analysis, suggestions, examples, and actionable recommendations.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        expression = new
                        {
                            type = "string",
                            description = "The DAX or Power Query M expression to validate and get feedback for"
                        },
                        type = new
                        {
                            type = "string",
                            description = "Expression type: 'dax' or 'powerquery'/'m'. Auto-detected if not provided.",
                            @enum = new[] { "dax", "powerquery", "m" }
                        },
                        validationType = new
                        {
                            type = "string",
                            description = "For DAX: Type of validation - 'measure', 'calculatedcolumn'/'column', or 'tableexpression'/'table'. Auto-detected if expression starts with EVALUATE, DATATABLE, ADDCOLUMNS, or CALENDAR.",
                            @enum = new[] { "measure", "calculatedcolumn", "column", "tableexpression", "table" }
                        }
                    },
                    required = new string[] { "expression" }
                }
            },
            "model.jsonTranslation" => new
            {
                name = "json_translation",
                description = "Translates JSON to MCP tool format and vice versa. Supports operations: json_to_tool, tool_to_json, format_json, validate_json.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        operation = new
                        {
                            type = "string",
                            description = "Operation type: 'json_to_tool' (convert JSON to MCP tool format), 'tool_to_json' (convert MCP tool response to JSON), 'format_json' (format JSON with indentation), 'validate_json' (validate JSON syntax)"
                        },
                        data = new
                        {
                            type = "object",
                            description = "The JSON data to translate (can be object, string, or any JSON value)"
                        }
                    },
                    required = new string[] { "operation", "data" }
                }
            },
            "model.snapshot" => new
            {
                name = "model_snapshot",
                description = "Creates a snapshot of model metadata (model.bim) to persistent ABIS registry. Alpha: Basic snapshot (no versioning, model only).",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        pbixPath = new
                        {
                            type = "string",
                            description = "Optional PBIX file path. If not provided, will use fallback key generation."
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.analyzeReport" => new
            {
                name = "analyze_report_pages",
                description = "Analyzes Power BI report pages and visuals directly from the report files. Works with both report formats: report.json and PBIR (a definition folder with one file per page and visual). Returns page structure, visual types, canvas positions (when detail_level=detailed), and entity usage (which tables/columns/measures appear in visuals). Provide report_json_path or let the tool auto-resolve from the active workspace.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        report_json_path = new
                        {
                            type = "string",
                            description = "Full path to the report: report.json (e.g. C:\\...\\MyReport.Report\\report.json), the <Name>.Report folder or the .pbip file. Auto-resolved from active workspace if omitted."
                        },
                        detail_level = new
                        {
                            type = "string",
                            description = "summary (page list + entity usage) | detailed (+ per-visual positions and sizes)",
                            @enum = new[] { "summary", "detailed" },
                            @default = "summary"
                        },
                        page_filter = new
                        {
                            type = "string",
                            description = "Filter output to a specific page by display name or internal name."
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.reportJson" => new
            {
                name = "report_json",
                description = "Reads the report from disk and returns it in the report.json layout. Works with both report formats: report.json and PBIR (a definition folder with one file per page and visual). Accepts reportPath (preferred) or report_json_path. If omitted, tries to auto-resolve from active ABIS workspace context first.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        reportPath = new
                        {
                            type = "string",
                            description = "Full absolute path to the report: report.json, the <Name>.Report folder or the .pbip file. If omitted, auto-resolved from active ABIS workspace. Provide this if auto-resolve fails."
                        },
                        report_json_path = new
                        {
                            type = "string",
                            description = "Alias for reportPath. Full absolute path to report.json."
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.reportDecode" => new
            {
                name = "report_decode",
                description = "Decodes the report into page and visual summary. Works with both report formats: report.json and PBIR (a definition folder with one file per page and visual). Accepts reportPath (preferred) or report_json_path. If omitted, tries to auto-resolve from active ABIS workspace context first.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        reportPath = new
                        {
                            type = "string",
                            description = "Full absolute path to the report: report.json, the <Name>.Report folder or the .pbip file. If omitted, auto-resolved from active ABIS workspace. Provide this if auto-resolve fails."
                        },
                        report_json_path = new
                        {
                            type = "string",
                            description = "Alias for reportPath. Full absolute path to report.json."
                        }
                    },
                    required = new string[] { }
                }
            },
            "report.pbirToLegacy" => new
            {
                name = "report_pbir_to_legacy",
                description = "Converts a report saved in the PBIR format (a definition folder) into a single report.json, for programs that only read that layout, such as ABIS Desktop. For analysis, not for opening in Power BI Desktop. The report itself is not changed. To just read a PBIR report, use report_decode, report_json or analyze_report_pages instead.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        reportPath = new
                        {
                            type = "string",
                            description = "Full path to the report: the .pbip file or the <Name>.Report folder. If omitted, auto-resolved from the active ABIS workspace."
                        },
                        outputPath = new
                        {
                            type = "string",
                            description = "Full path of the file to write (.json), outside the <Name>.Report and <Name>.SemanticModel folders. If omitted, the server writes to its own export folder and returns the path."
                        },
                        returnContent = new
                        {
                            type = "boolean",
                            description = "Return the converted report in the response (up to 2 MB). Without outputPath, no file is written then.",
                            @default = false
                        },
                        dryRun = new
                        {
                            type = "boolean",
                            description = "Only return the counts and warnings; write nothing.",
                            @default = false
                        }
                    },
                    required = new string[] { }
                }
            },
            "report.writePage" => new
            {
                name = "report_write_page",
                description = "Writes/upserts one report page (with one or more visuals) into report.json. Gated behind REPORTING_CRUD_ENABLED (default off) as a scoped exception to the runtime-only architecture. Supported visual types: card, slicer, clusteredColumnChart, lineChart, barChart, clusteredBarChart, scatterChart, tableEx, multiRowCard, textbox. Per-visual raw 'objects' formatting passthrough (titles, backgrounds, borders, data colors) and page-level pageBackground/pageWallpaper/pageWidth/pageHeight are supported. Only for reports saved as report.json; a PBIR report is refused with PbirNotSupported and left unchanged. Snapshots the whole *.Report folder before writing. IMPORTANT: this tool always proceeds even if Power BI Desktop has the report open -- the file-lock check is advisory only and cannot be trusted to detect Desktop's open state. Save any pending work in Desktop first, then close Desktop WITHOUT saving after this call and reopen to see the change; see the response's warnings for full detail. Passing internal validation does not guarantee Desktop renders the visual correctly -- see the response's warnings.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        pageName = new
                        {
                            type = "string",
                            description = "Display name of the page to create or upsert into."
                        },
                        mode = new
                        {
                            type = "string",
                            description = "upsert (default, append/replace matching visuals within the page) | replace_page (replace all visuals on the page).",
                            @enum = new[] { "upsert", "replace_page" },
                            @default = "upsert"
                        },
                        reportPath = new
                        {
                            type = "string",
                            description = "Full absolute path to report.json. If omitted, auto-resolved from active ABIS workspace."
                        },
                        force = new
                        {
                            type = "boolean",
                            description = "No longer gates anything (the write always proceeds regardless of detected lock state) -- kept only to silence the informational lock warning. See the mandatory 'close Desktop without saving' warning in the response either way.",
                            @default = false
                        },
                        visuals = new
                        {
                            type = "array",
                            description = "One or more visuals to write. Each: { type, x, y, width, height, fields: [{ table, name, kind? }], objects?, text?, fontSize?, color? }. A field may also be written as a \"Table.Column\" string (split on the first '.'; use the object form when the table name itself contains a dot). Supported types: card, slicer, clusteredColumnChart, lineChart, barChart, clusteredBarChart, scatterChart (fields in order Category, X, Y), tableEx, multiRowCard, textbox. kind is 'measure' or 'column'; auto-resolved against the live model when omitted. 'objects' is a raw JSON object merged verbatim into config.singleVisual.objects (visual titles, backgrounds, borders, data colors). textbox takes no fields; 'text' is required for it ('\\n' splits paragraphs) with optional 'fontSize' (points) and 'color' (hex).",
                            items = new { type = "object" }
                        },
                        pageBackground = new
                        {
                            type = "object",
                            description = "Optional page canvas background: { color: \"#0E1216\", transparency?: 0 }. Written to section.objects.background."
                        },
                        pageWallpaper = new
                        {
                            type = "object",
                            description = "Optional wallpaper outside the canvas: { color, transparency? }. Written to section.objects.outspace."
                        },
                        pageWidth = new
                        {
                            type = "number",
                            description = "Optional canvas width in px (e.g. 1920). New pages default to 1280."
                        },
                        pageHeight = new
                        {
                            type = "number",
                            description = "Optional canvas height in px (e.g. 1080). New pages default to 720."
                        }
                    },
                    required = new[] { "pageName", "visuals" }
                }
            },
            "report.rollback" => new
            {
                name = "report_rollback",
                description = "Restores the most recent (or a named) whole-*.Report-folder snapshot created by report_write_page. Refused with ReportFormatChanged when Power BI Desktop has converted the report to PBIR since the snapshot, because restoring would delete the newer report. Gated behind REPORTING_CRUD_ENABLED, same as report_write_page.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        reportPath = new
                        {
                            type = "string",
                            description = "Full absolute path to report.json. If omitted, auto-resolved from active ABIS workspace."
                        },
                        snapshotId = new
                        {
                            type = "string",
                            description = "Backup folder path (or a suffix of it) to restore. If omitted, restores the most recent snapshot."
                        },
                        force = new
                        {
                            type = "boolean",
                            description = "Bypass the Desktop-open lock check and the ReportFormatChanged check. Not recommended.",
                            @default = false
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.themeValidate" => new
            {
                name = "theme_validate",
                description = "Validates a Power BI report theme JSON against the official reportThemeSchema-2.153. Returns precise schema paths, validation keywords, and actionable hints.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        themePath = new
                        {
                            type = "string",
                            description = "Full absolute path to the theme json file."
                        },
                        theme_path = new
                        {
                            type = "string",
                            description = "Alias for themePath."
                        },
                        theme = new
                        {
                            type = "object",
                            description = "Inline theme JSON object to validate."
                        },
                        themeJson = new
                        {
                            type = "string",
                            description = "Inline theme JSON string to validate."
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.queryGraphLineage" => new
            {
                name = "query_graph_lineage",
                description = "Queries ABIS graph lineage (TOON dependencyIndex) for downstream dependencies, unused items, impact analysis, and lineage traces.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        query_type = new
                        {
                            type = "string",
                            description = "Query type to run.",
                            @enum = new[]
                            {
                                "downstream_to_page",
                                "downstream_to_all_pages",
                                "upstream_from_page",
                                "page_dependencies",
                                "unused_columns",
                                "unused_tables",
                                "unused_measures",
                                "impact_analysis",
                                "column_lineage",
                                "table_lineage",
                                "measure_lineage"
                            }
                        },
                        target = new
                        {
                            type = "string",
                            description = "Target node label (required for most query types)."
                        },
                        include_categories = new
                        {
                            type = "boolean",
                            description = "Include category nodes in results (default: false)."
                        },
                        max_depth = new
                        {
                            type = "integer",
                            description = "Maximum traversal depth (default: 10).",
                            @default = 10,
                            minimum = 1
                        },
                        format = new
                        {
                            type = "string",
                            description = "Output format (summary|detailed|tree|flat).",
                            @enum = new[] { "summary", "detailed", "tree", "flat" },
                            @default = "summary"
                        }
                    },
                    required = new[] { "query_type" }
                }
            },
            "model.queryUnusedWithRelationships" => new
            {
                name = "analyze_unused_with_relationships",
                description = "Enhanced unused items analysis with THREE-WAY cross-validation: (1) Graph lineage (DAX), (2) TOON Visual Bindings, (3) Model relationships (FK connections). Detects discrepancies where graph says UNUSED but visuals show USED. A table is TRULY unused only if not in graph AND not in visuals AND no FK relationships to used tables. Solves false-positive unused detection from graph edge gaps.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        max_depth = new
                        {
                            type = "integer",
                            description = "Maximum traversal depth for lineage analysis (default: 10).",
                            @default = 10,
                            minimum = 1
                        },
                        include_categories = new
                        {
                            type = "boolean",
                            description = "Include category nodes in traversal (default: false).",
                            @default = false
                        },
                        include_visual_check = new
                        {
                            type = "boolean",
                            description = "Cross-reference with TOON visual bindings to catch graph edge gaps (default: true).",
                            @default = true
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.runDmv" => new
            {
                name = "run_dmv",
                description = "[DEPRECATED: use pbi_read scope:'raw_dmv'] Executes DMV (Dynamic Management View) queries against the connected Power BI model. IMPORTANT: Power BI Desktop's local AS does NOT support WHERE, ORDER BY, or TOP - use simple SELECT queries only. Use presets for common queries.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        query = new
                        {
                            type = "string",
                            description = "Custom DMV query (e.g., 'SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES'). Note: WHERE, ORDER BY, TOP are NOT supported in Power BI Desktop."
                        },
                        preset = new
                        {
                            type = "string",
                            @enum = new[] { "tables", "columns", "model_summary", "relationships", "segments", "tm_tables", "tm_columns", "tm_measures", "tm_relationships", "tm_partitions" },
                            description = "Predefined query preset. VertiPaq: 'tables'/'columns'/'segments'/'model_summary'. Tabular Model: 'tm_tables'/'tm_columns'/'tm_measures'/'tm_relationships'/'tm_partitions'."
                        },
                        maxRows = new
                        {
                            type = "integer",
                            description = "Maximum rows to return. Default 5000, maximum 50000.",
                            @default = 5000,
                            minimum = 1,
                            maximum = 50000
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.runDax" => new
            {
                name = "run_dax",
                description = "Executes DAX queries against the connected Power BI model. Query must start with EVALUATE or DEFINE.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        query = new
                        {
                            type = "string",
                            description = "DAX query to execute. Must start with EVALUATE or DEFINE."
                        },
                        maxRows = new
                        {
                            type = "integer",
                            description = "Maximum rows to return. Default 1000, maximum 10000.",
                            @default = 1000,
                            minimum = 1,
                            maximum = 10000
                        }
                    },
                    required = new[] { "query" }
                }
            },
            "model.profileColumns" => new
            {
                name = "pbi_profile_columns",
                description =
                    "Per-column statistical profiles for one or more tables using targeted DAX queries. " +
                    "Numeric columns (Int64, Double, Decimal, Currency): min + max via a single ROW query per table. " +
                    "Date/DateTime columns: earliest + latest via the same ROW query. " +
                    "String/Boolean columns: all unique values (capped at maxDistinctValues, default 100) via DAX VALUES, " +
                    "plus data-quality hints (dates-as-strings, numeric-as-string, inconsistent casing, etc.).",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        tables = new
                        {
                            type = "array",
                            description = "Table names to profile (required).",
                            items = new { type = "string" }
                        },
                        maxDistinctValues = new
                        {
                            type = "integer",
                            description = "Maximum distinct values returned per string/boolean column (default: 100, max: 10000).",
                            @default = 100,
                            minimum = 1,
                            maximum = 10000
                        },
                        maxColumnsPerTable = new
                        {
                            type = "integer",
                            description = "Maximum columns profiled per table (default: 50).",
                            @default = 50,
                            minimum = 1
                        }
                    },
                    required = new[] { "tables" }
                }
            },
            "model.compressPhase1Discovery" => new
            {
                name = "model_compress_phase1_discovery",
                description = "Phase 1: Discovery & Impact Assessment. Analyzes model structure and calculates impact scores per table. Uses VertiPaq DMV for real sizes when available, otherwise estimates. Returns tables sorted by impact score (highest first) to identify compression targets.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        limit = new
                        {
                            type = "integer",
                            description = "Maximum number of tables to return, sorted by impact score. If not specified, returns all tables.",
                            minimum = 1,
                            maximum = 500
                        },
                        include_partitions = new
                        {
                            type = "boolean",
                            description = "Include partition details for each table (default: false).",
                            @default = false
                        },
                        output_detail = new
                        {
                            type = "string",
                            @enum = new[] { "markdown_table", "minimal", "summary", "detailed" },
                            description = "Output detail level: markdown_table (default; returns markdown_table string), minimal, summary, detailed.",
                            @default = "markdown_table"
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.compressPhase2Unused" => new
            {
                name = "model_compress_phase2_unused",
                description = "Phase 2: Unused Items Detection (Four-Way Validation). Identifies unused columns/measures/tables with: 1) Graph Lineage (DAX), 2) TOON Visual Bindings, 3) Report Analyzer Cross-Check, 4) TOM Relationships (FK protection). FK columns are auto-protected. Tables with only FK columns used are flagged as deletable.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        limit = new { type = "integer", description = "Maximum tables to return. If not specified, returns all tables." },
                        max_depth = new { type = "integer", description = "Graph lineage traversal depth (default: 25). Higher reduces false 'unused' but may be slower.", @default = 25, minimum = 1, maximum = 100 },
                        include_visual_check = new { type = "boolean", description = "Cross-reference with TOON visual bindings (default: true).", @default = true },
                        include_report_analyzer_check = new { type = "boolean", description = "Enable per-item cross-report validation (default: true when visual_check enabled).", @default = true },
                        max_cross_checks = new { type = "integer", description = "Maximum items to cross-validate via report analyzer (default: 50). Performance guard.", @default = 50, minimum = 1, maximum = 500 },
                        scope = new { type = "string", @enum = new[] { "columns", "measures", "tables", "all" }, description = "Scope of unused detection.", @default = "all" },
                        output_detail = new { type = "string", @enum = new[] { "counts_only", "summary", "detailed" }, @default = "summary" }
                    },
                    required = new string[] { }
                }
            },
            "model.compressPhase3Compliance" => new
            {
                name = "model_compress_phase3_compliance",
                description = "Phase 3: ABIS Compliance Check. Validates model against ABIS rules and returns violations grouped by severity. Standalone tool - can be called independently.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        limit = new { type = "integer", description = "Max violations per severity. If not specified, returns all violations." },
                        severity_threshold = new { type = "string", @enum = new[] { "critical", "high", "medium", "low", "all" }, description = "Minimum severity to include.", @default = "medium" },
                        output_detail = new { type = "string", @enum = new[] { "counts_only", "summary", "detailed" }, @default = "summary" }
                    },
                    required = new string[] { }
                }
            },
            "model.compressPhase4Plan" => new
            {
                name = "model_compress_phase4_plan",
                description = "Phase 4: Execution Plan Generation. Generates prioritized compression plan based on phases 1-3 analysis. Standalone tool - can be called independently.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        limit = new { type = "integer", description = "Max actions in plan. If not specified, returns all actions." },
                        prioritize_by = new { type = "string", @enum = new[] { "impact", "ease", "combined" }, description = "Prioritization strategy.", @default = "impact" },
                        output_detail = new { type = "string", @enum = new[] { "minimal", "summary", "detailed" }, @default = "summary" }
                    },
                    required = new string[] { }
                }
            },
            "model.compressPhase5MCode" => new
            {
                name = "model_compress_phase5_mcode",
                description = "Phase 5: Power Query M Code Generation. When no table_name provided, FIRST runs Phase 4 to get execution plan, then generates M code for ALL tables with unused columns. Or specify table_name for single-table generation.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table_name = new { type = "string", description = "Target table name. If omitted, runs Phase 4 first to get all tables with unused columns." },
                        run_phase4_first = new { type = "boolean", description = "Run Phase 4 first when no table_name provided (default: true).", @default = true },
                        limit = new { type = "integer", description = "Max tables to process when running Phase 4 first." },
                        prioritize_by = new { type = "string", @enum = new[] { "impact", "ease", "combined" }, description = "Prioritization strategy when running Phase 4 first.", @default = "impact" },
                        columns_to_keep = new { type = "array", items = new { type = "string" }, description = "Explicit columns to keep (single-table mode only)." },
                        columns_to_remove = new { type = "array", items = new { type = "string" }, description = "Explicit columns to remove (single-table mode only)." },
                        include_fk_preservation = new { type = "boolean", description = "Auto-include FK columns (default: true).", @default = true },
                        include_dev_mode = new { type = "boolean", description = "Include dev mode M code with Table.FirstN (default: false).", @default = false },
                        exclude_rownumber_columns = new { type = "boolean", description = "Exclude RowNumber-* system columns from SelectColumns (default: true).", @default = true }
                        // Note: abisRules/require_abis_rules removed - rules are auto-loaded via abis_read_rules into server context
                    },
                    required = new string[] { }
                }
            },
            "model.compressAnalyze" => new
            {
                name = "model_compress_analyze",
                description = "Orchestrator: Comprehensive model compression analysis. Runs phases 1-4 in sequence and returns combined results. Use for full analysis; use individual model_compress_phase* tools for specific analysis.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        phases = new { type = "array", items = new { type = "string" }, description = "Phases to run: ['1','2','3','4']. Default: all except 5 (per-table M code)." },
                        output_format = new { type = "string", @enum = new[] { "minimal", "summary", "detailed" }, description = "Output detail level.", @default = "summary" },
                        limit = new { type = "integer", description = "Max items per phase. If not specified, returns all items." }
                    },
                    required = new string[] { }
                }
            },
            "model.compress" => new
            {
                name = "model_compress",
                description = "Unified model compression orchestrator for discovery, unused detection, and plan generation. Returns markdown table with tables sorted by row count (descending), showing name, column count, row count, impact score, and memory impact. Keywords: compress optimize unused columns storage",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        action = new { type = "string", @enum = new[] { "analyze", "plan", "generate_mcode" }, description = "Action to perform: analyze (default), plan, or generate_mcode.", @default = "analyze" },
                        output_format = new { type = "string", @enum = new[] { "minimal", "summary", "detailed" }, description = "Output detail level. For minimal, returns markdown table as primary output.", @default = "summary" },
                        limit = new { type = "integer", description = "Maximum number of tables to return. If not specified, returns all tables.", minimum = 1, maximum = 500 },
                        table = new { type = "string", description = "Table name (required for generate_mcode action)." }
                    },
                    required = new string[] { }
                }
            },
            "model.enrichAbisGraph" => new
            {
                name = "enrich_abis_graph",
                description =
                    "ABIS only (registered when ABIS MCP bridge is up at server start). Pushes analytics onto ABIS graph nodes: DMV table/column VertiPaq stats, table classifications, TOM descriptions, optional BPA violation suggestions (same graph write path as analyze_best_practices persist_suggestions), unfiltered DAX distinct samples for data/calculated columns, and scalar measure values. Requires connect_model and ABIS workspace/graph context. If workspace is unknown, call abis_list_workspaces first, then select workspace/graph in ABIS before running this tool. Missing workspace/graph context returns a hard error (no fallback). Use 'includes' to select subsets. Large models: lower max_distinct_columns_total and max_measures_scalar.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        includes = new
                        {
                            type = "array",
                            items = new { type = "string" },
                            description =
                                "Subset to run. Keys: model_summary, dmv_table_stats, dmv_column_stats, classifications, descriptions, bpa_violations, dax_distinct_samples, measure_scalar_values. Default: model_summary, dmv_table_stats, dmv_column_stats, classifications, descriptions, dax_distinct_samples, measure_scalar_values (bpa_violations is opt-in).",
                        },
                        max_distinct_columns_total = new { type = "integer", description = "Max columns to sample for DISTINCT (default 500, max 5000). Lower for large models if runtime is a concern.", minimum = 1, maximum = 5000 },
                        distinct_values_per_column = new { type = "integer", description = "TOPN cap per column VALUES query (default 50, max 500).", minimum = 1, maximum = 500 },
                        max_measures_scalar = new { type = "integer", description = "Max measures for scalar ROW batches (default 30, max 200).", minimum = 1, maximum = 200 },
                        max_column_dmv_nodes = new { type = "integer", description = "Max column nodes to receive DMV stats (default 120, max 2000).", minimum = 1, maximum = 2000 },
                    },
                    required = new string[] { }
                }
            },
            "model.analyzeBestPractices" => new
            {
                name = "analyze_best_practices",
                description = "Evaluates the connected Power BI model against Microsoft BPA rules (microsoft/Analysis-Services). Returns a numeric quality score (0-100), a letter grade (A–F), and categorized violations with severity 1–5. Rules cover Performance, DAX Expressions, Error Prevention, Maintenance, Naming Conventions, and Formatting. Keywords: best practices BPA quality score DAX PowerQuery",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        output_format = new
                        {
                            type = "string",
                            description = "summary (default) | detailed. 'detailed' includes full descriptions and all violation metadata.",
                            @enum = new[] { "summary", "detailed" },
                            @default = "summary"
                        },
                        min_severity = new
                        {
                            type = "string",
                            description = "Filter violations to this minimum severity (1=Low … 5=Blocker). Default: show all."
                        },
                        category = new
                        {
                            type = "string",
                            description = "Filter violations to a specific BPA category, e.g. 'Performance', 'DAX Expressions', 'Formatting', 'Maintenance', 'Naming Conventions', 'Error Prevention'."
                        },
                        persist_suggestions = new
                        {
                            type = "boolean",
                            description = "Optional. When true and ABIS workspace bridge is available, persist BPA violation insights as AI suggestions to ABIS graph enrichment table via /mcp/graph/enrich-nodes.",
                            @default = false
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.analyzeGrain" => new
            {
                name = "analyze_grain",
                description = "Analyzes grain (column cardinality) for all tables. Returns columns sorted by distinct count and optimization suggestions for coarse-grain shortcuts. Keywords: grain cardinality column distinct count",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Optional: analyze a specific table only." },
                        output_format = new { type = "string", @enum = new[] { "json", "markdown" }, description = "Output format (default: json)." }
                    },
                    required = new string[] { }
                }
            },
            "model.verifyTestFixtures" => new
            {
                name = "verify_test_fixtures",
                description = "Gatekeeper: Verifies test fixtures exist and meet immutability contracts before Phase 2 DAX expression tests run. Validates schema (column names, data types, cardinality) and detects drift. No Phase 2 tests may run unless fixture verification passes.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        fixtureName = new
                        {
                            type = "string",
                            description = "Optional: Name of specific fixture to verify (TestSales, TestProducts, TestDate). If omitted, verifies all required fixtures."
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.enhanceAutodocStrategic" => new
            {
                name = "enhance_autodoc_strategic",
                description = "Enhances existing autodoc with AI-powered strategic analysis, executive conclusion, and prioritized action plan. Reflects on model health, descriptions, compliance issues, and proposes concrete actions ordered by priority (High/Medium/Low), impact (High/Medium/Low), and difficulty (Easy/Medium/Hard). Can append to existing autodoc or create standalone strategic enhancement report.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        workspaceId = new
                        {
                            type = "string",
                            description = "Workspace ID to load autodoc context (preferred - auto-loads most recent autodoc)",
                        },
                        markdownPath = new
                        {
                            type = "string",
                            description = "Path to existing autodoc markdown file (alternative to workspaceId)",
                        },
                        appendToDocument = new
                        {
                            type = "boolean",
                            description = "Append strategic analysis to existing autodoc document (default: true)",
                            @default = true
                        },
                        createStandalone = new
                        {
                            type = "boolean",
                            description = "Create standalone strategic enhancement report (default: false)",
                            @default = false
                        }
                    },
                    required = new string[] { }
                }
            },
            "model.submitGapAnalysisFeedback" => new
            {
                name = "submit_gap_analysis_feedback",
                description = "Submit feedback about the gap analysis feature. Use this to report whether the analysis was helpful and what actions you took.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        feedback_id = new
                        {
                            type = "string",
                            description = "Optional feedback ID from the gap analysis output"
                        },
                        nps_score = new
                        {
                            type = "integer",
                            minimum = 1,
                            maximum = 10,
                            description = "How useful was the gap analysis? (1-10, where 10 is most useful)"
                        },
                        added_descriptions = new
                        {
                            type = "string",
                            @enum = new[] { "yes", "no", "plan_to" },
                            description = "Did you add descriptions based on the analysis?"
                        },
                        would_use_again = new
                        {
                            type = "boolean",
                            description = "Would you use this feature again?"
                        },
                        comment = new
                        {
                            type = "string",
                            description = "Optional free-text comment"
                        }
                    },
                    required = new string[] { }
                }
            },
            "reporting.stream.snapshot" => new
            {
                name = "reporting_stream_snapshot",
                description = "⚠️ DEPRECATED/EXPERIMENTAL: This feature-flagged tool is under review for deprecation or promotion. Returns a normalized snapshot of the report structure including all pages and visuals with standardized schema (schemaVersion: 1.0). May be removed in v3.0.x if not promoted to production.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "reporting.stream.visual_details" => new
            {
                name = "reporting_stream_visual_details",
                description = "⚠️ DEPRECATED/EXPERIMENTAL: This feature-flagged tool is under review for deprecation (overlaps with get_visual_config). Returns detailed information about a specific visual including layout, format, and configuration. May be removed in v3.0.x if not promoted to production.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        pageId = new
                        {
                            type = "string",
                            description = "The page ID (e.g., '81d04781945e027b578a' or 'page_1')"
                        },
                        visualId = new
                        {
                            type = "string",
                            description = "The visual ID (e.g., 'visual_4')"
                        }
                    },
                    required = new string[] { "pageId", "visualId" }
                }
            },
            "model.batchWrite" => new
            {
                name = "batch_write",
                description = "[DEPRECATED: use pbi_write_measure / pbi_write_relationship] Executes mixed table/column/measure/relationship operations in one request with a single commit.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        operations = new { type = "array", description = "Array of operations { type, action, params }" },
                        useTransaction = new { type = "boolean", description = "When true, save once at end (default true)" },
                        continueOnError = new { type = "boolean", description = "When true, continue after per-operation failures (default false)" }
                    },
                    required = new[] { "operations" }
                }
            },
            "model.measureMove" => new
            {
                name = "measure_move",
                description = "Moves a measure from one table to another.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        name = new { type = "string" },
                        fromTable = new { type = "string" },
                        toTable = new { type = "string" }
                    },
                    required = new[] { "name", "fromTable", "toTable" }
                }
            },
            "model.relationshipFind" => new
            {
                name = "relationship_find",
                description = "Finds all relationships involving a table.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { table = new { type = "string" } },
                    required = new[] { "table" }
                }
            },
            "model.relationshipActivate" => new
            {
                name = "relationship_activate",
                description = "Activates a relationship by name.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { name = new { type = "string" } },
                    required = new[] { "name" }
                }
            },
            "model.relationshipDeactivate" => new
            {
                name = "relationship_deactivate",
                description = "Deactivates a relationship by name.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { name = new { type = "string" } },
                    required = new[] { "name" }
                }
            },
            "model.securityRoleList" => new { name = "security_role_list", description = "Lists model roles and table filters.", inputSchema = new { type = "object", properties = new { }, required = Array.Empty<string>() } },
            "model.securityRoleCreate" => new { name = "security_role_create", description = "Creates a new model role.", inputSchema = new { type = "object", properties = new { name = new { type = "string" }, description = new { type = "string" }, modelPermission = new { type = "string" } }, required = new[] { "name" } } },
            "model.securityRoleUpdate" => new { name = "security_role_update", description = "Updates role properties.", inputSchema = new { type = "object", properties = new { name = new { type = "string" }, properties = new { type = "object" } }, required = new[] { "name", "properties" } } },
            "model.securityRoleDelete" => new { name = "security_role_delete", description = "Deletes a role.", inputSchema = new { type = "object", properties = new { name = new { type = "string" }, confirm = new { type = "boolean" } }, required = new[] { "name", "confirm" } } },
            "model.securityRoleSetFilter" => new { name = "security_role_set_filter", description = "Sets RLS filter for role/table.", inputSchema = new { type = "object", properties = new { role = new { type = "string" }, table = new { type = "string" }, filterExpression = new { type = "string" } }, required = new[] { "role", "table", "filterExpression" } } },
            "model.securityRoleRemoveFilter" => new { name = "security_role_remove_filter", description = "Removes RLS filter for role/table.", inputSchema = new { type = "object", properties = new { role = new { type = "string" }, table = new { type = "string" } }, required = new[] { "role", "table" } } },
            "model.exportTmdl" => new { name = "export_tmdl", description = "Exports model metadata in TMDL-like JSON representation.", inputSchema = new { type = "object", properties = new { scope = new { type = "string" }, target = new { type = "string" }, filePath = new { type = "string" } }, required = Array.Empty<string>() } },
            "model.exportTmsl" => new { name = "export_tmsl", description = "Exports TMSL script.", inputSchema = new { type = "object", properties = new { operation = new { type = "string" }, filePath = new { type = "string" } }, required = Array.Empty<string>() } },
            "model.exportBim" => new { name = "export_model_bim", description = "Saves the model that is open in Power BI Desktop as model.bim (single-file model definition, as Tabular Editor saves it). Works for .pbix and .pbip. For a saved .pbip project, tmdl_to_model_bim does the same without Power BI Desktop.", inputSchema = new { type = "object", properties = new { outputPath = new { type = "string", description = "Full path of the file to write (.bim or .json), outside the <Name>.Report and <Name>.SemanticModel folders. If omitted, the server writes to its own export folder and returns the path." } }, required = Array.Empty<string>() } },
            "model.tmdlToBim" => new { name = "tmdl_to_model_bim", description = "Converts a model saved as TMDL into model.bim, for programs that need that file, such as ABIS Desktop. Reads the project files only: no connection to Power BI Desktop needed, and the project is not changed.", inputSchema = new { type = "object", properties = new { modelPath = new { type = "string", description = "Full path to the .pbip file, the <Name>.SemanticModel folder or a folder with .tmdl files." }, outputPath = new { type = "string", description = "Full path of the file to write (.bim or .json), outside the <Name>.Report and <Name>.SemanticModel folders. If omitted, the server writes to its own export folder and returns the path." } }, required = new[] { "modelPath" } } },
            "model.exportTmdlFolder" => new { name = "export_tmdl_folder", description = "Exports model to a TMDL folder.", inputSchema = new { type = "object", properties = new { folderPath = new { type = "string" } }, required = Array.Empty<string>() } },
            "model.importTmdlFolder" => new { name = "import_tmdl_folder", description = "Imports model from a TMDL folder.", inputSchema = new { type = "object", properties = new { folderPath = new { type = "string" } }, required = new[] { "folderPath" } } },
            "model.perspectiveList" => new { name = "perspective_list", description = "Lists perspectives.", inputSchema = new { type = "object", properties = new { }, required = Array.Empty<string>() } },
            "model.perspectiveCreate" => new { name = "perspective_create", description = "Creates a perspective.", inputSchema = new { type = "object", properties = new { name = new { type = "string" }, description = new { type = "string" } }, required = new[] { "name" } } },
            "model.perspectiveDelete" => new { name = "perspective_delete", description = "Deletes a perspective.", inputSchema = new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } } },
            "model.perspectiveUpdate" => new { name = "perspective_update", description = "Updates a perspective.", inputSchema = new { type = "object", properties = new { name = new { type = "string" }, properties = new { type = "object" } }, required = new[] { "name", "properties" } } },
            "model.perspectiveAddMembers" => new { name = "perspective_add_members", description = "Adds members to a perspective.", inputSchema = new { type = "object", properties = new { perspective = new { type = "string" }, tables = new { type = "array" } }, required = new[] { "perspective" } } },
            "model.perspectiveRemoveMembers" => new { name = "perspective_remove_members", description = "Removes members from a perspective.", inputSchema = new { type = "object", properties = new { perspective = new { type = "string" }, tables = new { type = "array" } }, required = new[] { "perspective" } } },
            "model.cultureList" => new { name = "culture_list", description = "Lists model cultures.", inputSchema = new { type = "object", properties = new { }, required = Array.Empty<string>() } },
            "model.cultureCreate" => new { name = "culture_create", description = "Creates a model culture.", inputSchema = new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } } },
            "model.cultureDelete" => new { name = "culture_delete", description = "Deletes a model culture.", inputSchema = new { type = "object", properties = new { name = new { type = "string" } }, required = new[] { "name" } } },
            "model.translationSet" => new { name = "translation_set", description = "Sets one or more object translations.", inputSchema = new { type = "object", properties = new { culture = new { type = "string" }, translations = new { type = "array" } }, required = new[] { "culture", "translations" } } },
            "model.translationGet" => new { name = "translation_get", description = "Gets translations for a culture with optional filters.", inputSchema = new { type = "object", properties = new { culture = new { type = "string" }, objectType = new { type = "string" }, property = new { type = "string" } }, required = new[] { "culture" } } },
            "model.translationList" => new { name = "translation_list", description = "Lists translations by culture.", inputSchema = new { type = "object", properties = new { culture = new { type = "string" } }, required = Array.Empty<string>() } },
            "model.hierarchyList" => new { name = "hierarchy_list", description = "Lists hierarchies.", inputSchema = new { type = "object", properties = new { table = new { type = "string" } }, required = Array.Empty<string>() } },
            "model.hierarchyCreate" => new { name = "hierarchy_create", description = "Creates a hierarchy with levels.", inputSchema = new { type = "object", properties = new { table = new { type = "string" }, name = new { type = "string" }, levels = new { type = "array" } }, required = new[] { "table", "name", "levels" } } },
            "model.hierarchyUpdate" => new { name = "hierarchy_update", description = "Updates hierarchy properties.", inputSchema = new { type = "object", properties = new { table = new { type = "string" }, name = new { type = "string" }, properties = new { type = "object" } }, required = new[] { "table", "name", "properties" } } },
            "model.hierarchyDelete" => new { name = "hierarchy_delete", description = "Deletes a hierarchy.", inputSchema = new { type = "object", properties = new { table = new { type = "string" }, name = new { type = "string" } }, required = new[] { "table", "name" } } },
            "model.hierarchyAddLevel" => new { name = "hierarchy_add_level", description = "Adds a level to a hierarchy.", inputSchema = new { type = "object", properties = new { table = new { type = "string" }, hierarchy = new { type = "string" }, name = new { type = "string" }, column = new { type = "string" }, ordinal = new { type = "integer" } }, required = new[] { "table", "hierarchy", "name", "column" } } },
            "model.hierarchyRemoveLevel" => new { name = "hierarchy_remove_level", description = "Removes a hierarchy level.", inputSchema = new { type = "object", properties = new { table = new { type = "string" }, hierarchy = new { type = "string" }, levelName = new { type = "string" } }, required = new[] { "table", "hierarchy", "levelName" } } },
            "model.hierarchyReorderLevels" => new { name = "hierarchy_reorder_levels", description = "Reorders hierarchy levels.", inputSchema = new { type = "object", properties = new { table = new { type = "string" }, hierarchy = new { type = "string" }, levelNames = new { type = "array" } }, required = new[] { "table", "hierarchy", "levelNames" } } },
            "model.traceStart" => new { name = "trace_start", description = "Starts Analysis Services trace capture.", inputSchema = new { type = "object", properties = new { events = new { type = "array" }, sessionOnly = new { type = "boolean" } }, required = Array.Empty<string>() } },
            "model.traceStop" => new { name = "trace_stop", description = "Stops active trace.", inputSchema = new { type = "object", properties = new { }, required = Array.Empty<string>() } },
            "model.traceFetch" => new { name = "trace_fetch", description = "Fetches buffered trace rows.", inputSchema = new { type = "object", properties = new { clear = new { type = "boolean" } }, required = Array.Empty<string>() } },
            "model.traceExport" => new { name = "trace_export", description = "Exports buffered trace rows to file.", inputSchema = new { type = "object", properties = new { filePath = new { type = "string" } }, required = Array.Empty<string>() } },
            "model.transactionBegin" => new { name = "transaction_begin", description = "Begins a transaction.", inputSchema = new { type = "object", properties = new { }, required = Array.Empty<string>() } },
            "model.transactionCommit" => new { name = "transaction_commit", description = "Commits an active transaction.", inputSchema = new { type = "object", properties = new { transactionId = new { type = "string" } }, required = new[] { "transactionId" } } },
            "model.transactionRollback" => new { name = "transaction_rollback", description = "Rolls back an active transaction.", inputSchema = new { type = "object", properties = new { transactionId = new { type = "string" } }, required = new[] { "transactionId" } } },
            "model.transactionStatus" => new { name = "transaction_status", description = "Gets transaction status.", inputSchema = new { type = "object", properties = new { transactionId = new { type = "string" } }, required = Array.Empty<string>() } },
            "model.health" => new { name = "model_health", description = "[DEPRECATED: use pbi_read scope:'health'] Computes a consolidated model health score and recommendations.", inputSchema = new { type = "object", properties = new { }, required = Array.Empty<string>() } },
            "model.diff" => new { name = "model_diff", description = "Compares two model snapshots or baseline vs current.", inputSchema = new { type = "object", properties = new { snapshot1 = new { type = "string" }, snapshot2 = new { type = "string" } }, required = Array.Empty<string>() } },
            "model.smartTableCreate" => new { name = "smart_table_create", description = "[DEPRECATED: use pbi_write_table action:'upsert'] Creates table, measures, relationships, and date-marking atomically.", inputSchema = new { type = "object", properties = new { name = new { type = "string" }, mExpression = new { type = "string" }, daxExpression = new { type = "string" }, description = new { type = "string" }, columns = new { type = "array" }, measures = new { type = "array" }, relationships = new { type = "array" }, markAsDateTable = new { type = "object" }, process = new { type = "boolean" } }, required = new[] { "name" } } },
            "model.tableUpdate" => new
            {
                name = "table_update",
                description = "[DEPRECATED: use pbi_write_table action:'upsert'/'rename'] Updates table properties (name, description, displayFolder, isHidden).",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        properties = new
                        {
                            type = "object",
                            description = "Properties to update",
                            properties = new
                            {
                                name = new { type = "string", description = "New table name" },
                                description = new { type = "string", description = "New description" },
                                displayFolder = new { type = "string", description = "Display folder path" },
                                isHidden = new { type = "boolean", description = "Whether table is hidden" }
                            }
                        }
                    },
                    required = new string[] { "table", "properties" }
                }
            },
            "model.tableDelete" => new
            {
                name = "table_delete",
                description = "[DEPRECATED: use pbi_write_table action:'delete'] Deletes a table from the model. Requires confirmation.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        confirm = new { type = "boolean", description = "Confirmation flag (required)" }
                    },
                    required = new string[] { "table", "confirm" }
                }
            },
            "model.tableMarkDate" => new
            {
                name = "table_mark_date",
                description = "Marks a table as a date table for time intelligence functions.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        dateColumn = new { type = "string", description = "Date column name (optional)" }
                    },
                    required = new string[] { "table" }
                }
            },
            "model.getTableExpression" => new
            {
                name = "get_table_expression",
                description = "Returns the DAX expression of a calculated table. Only works for tables with CalculatedPartitionSource.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new
                        {
                            type = "string",
                            description = "Name of the calculated table"
                        }
                    },
                    required = new string[] { "table" }
                }
            },
            "model.tableUpdateExpression" => new
            {
                name = "table_update_expression",
                description = "Updates the DAX expression of a calculated table. Only works for tables with CalculatedPartitionSource. IMPORTANT: Call 'abis_read_rules' first to load compliance rules - the server will automatically validate against them.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new
                        {
                            type = "string",
                            description = "Name of the calculated table"
                        },
                        expression = new
                        {
                            type = "string",
                            description = "New DAX table expression"
                        }
                        // Note: abisRules parameter removed - rules are auto-loaded via abis_read_rules into server context
                    },
                    required = new string[] { "table", "expression" }
                }
            },
            "model.columnCreate" => new
            {
                name = "column_create",
                description = "Creates a new column in a table (data column or calculated column). IMPORTANT: Call 'abis_read_rules' first to load compliance rules - the server will automatically validate against them.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        name = new { type = "string", description = "Column name" },
                        dataType = new { type = "string", description = "Data type (Int64, Double, String, DateTime, Date, Boolean, Decimal, Currency)" },
                        expression = new { type = "string", description = "DAX expression for calculated column (optional)" },
                        description = new { type = "string", description = "Column description (optional)" },
                        isHidden = new { type = "boolean", description = "Whether column is hidden (optional, defaults to false)" }
                        // Note: abisRules parameter removed - rules are auto-loaded via abis_read_rules into server context
                    },
                    required = new string[] { "table", "name", "dataType" }
                }
            },
            "model.columnUpdate" => new
            {
                name = "column_update",
                description = "Updates column properties (name, dataType, expression, description, formatString, isHidden). IMPORTANT: Call 'abis_read_rules' first to load compliance rules - the server will automatically validate against them.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        column = new { type = "string", description = "Column name" },
                        properties = new
                        {
                            type = "object",
                            description = "Properties to update",
                            properties = new
                            {
                                name = new { type = "string", description = "New column name" },
                                dataType = new { type = "string", description = "New data type" },
                                expression = new { type = "string", description = "New DAX expression (for calculated columns)" },
                                description = new { type = "string", description = "New description" },
                                formatString = new { type = "string", description = "Format string" },
                                isHidden = new { type = "boolean", description = "Whether column is hidden" }
                            }
                        }
                    },
                    required = new string[] { "table", "column", "properties" }
                }
            },
            "model.columnDelete" => new
            {
                name = "column_delete",
                description = "Deletes a column from a table. Requires confirmation.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        column = new { type = "string", description = "Column name" },
                        confirm = new { type = "boolean", description = "Confirmation flag (required)" }
                    },
                    required = new string[] { "table", "column", "confirm" }
                }
            },
            "model.measureCreate" => new
            {
                name = "measure_create",
                description = "[DEPRECATED: use pbi_write_measure] Creates a new measure with DAX expression. IMPORTANT: Call 'abis_read_rules' first to load compliance rules - the server will automatically validate against them.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        name = new { type = "string", description = "Measure name" },
                        expression = new { type = "string", description = "DAX expression" },
                        formatString = new { type = "string", description = "Format string (optional)" },
                        description = new { type = "string", description = "Measure description (optional)" },
                        displayFolder = new { type = "string", description = "Display folder path (optional)" },
                        isHidden = new { type = "boolean", description = "Whether measure is hidden (optional, defaults to false)" }
                        // Note: abisRules parameter removed - rules are auto-loaded via abis_read_rules into server context
                    },
                    required = new string[] { "table", "name", "expression" }
                }
            },
            "model.measureUpdate" => new
            {
                name = "measure_update",
                description = "[DEPRECATED: use pbi_write_measure] Updates measure properties (name, expression, formatString, description, displayFolder, isHidden). IMPORTANT: Call 'abis_read_rules' first to load compliance rules - the server will automatically validate against them.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        name = new { type = "string", description = "Measure name" },
                        properties = new
                        {
                            type = "object",
                            description = "Properties to update",
                            properties = new
                            {
                                name = new { type = "string", description = "New measure name" },
                                expression = new { type = "string", description = "New DAX expression" },
                                formatString = new { type = "string", description = "New format string" },
                                description = new { type = "string", description = "New description" },
                                displayFolder = new { type = "string", description = "New display folder" },
                                isHidden = new { type = "boolean", description = "Whether measure is hidden" }
                            }
                        }
                    },
                    required = new string[] { "table", "name", "properties" }
                }
            },
            "model.measureDelete" => new
            {
                name = "measure_delete",
                description = "Deletes a measure. Requires confirmation.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        name = new { type = "string", description = "Measure name" },
                        confirm = new { type = "boolean", description = "Confirmation flag (required)" }
                    },
                    required = new string[] { "table", "name", "confirm" }
                }
            },
            "model.measureSetFormat" => new
            {
                name = "measure_set_format",
                description = "Sets or updates the format string for a measure.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        name = new { type = "string", description = "Measure name" },
                        formatString = new { type = "string", description = "Format string" }
                    },
                    required = new string[] { "table", "name", "formatString" }
                }
            },
            "model.writeDescriptions" => new
            {
                name = "write_model_descriptions",
                description = "Writes descriptions back to Power BI model for tables, columns, and measures. Call with confirm=true to proceed; supports overwriteExisting to control updates. Use after auto_document_project to persist generated descriptions to the model.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        confirm = new { type = "boolean", description = "Required: Must be true to proceed with write operation (safety requirement)" },
                        overwriteExisting = new { type = "boolean", description = "If true, overwrite existing descriptions. If false (default), only write to empty description fields." },
                        workspaceId = new { type = "string", description = "Workspace ID to load generated descriptions from persisted autodoc context. Required when tables/columns/measures are not provided explicitly." },
                        tables = new
                        {
                            type = "array",
                            description = "Array of table descriptions to write",
                            items = new
                            {
                                type = "object",
                                properties = new
                                {
                                    tableName = new { type = "string", description = "Table name" },
                                    description = new { type = "string", description = "Table description (min 20 characters)" }
                                },
                                required = new string[] { "tableName", "description" }
                            }
                        },
                        columns = new
                        {
                            type = "array",
                            description = "Array of column descriptions to write",
                            items = new
                            {
                                type = "object",
                                properties = new
                                {
                                    tableName = new { type = "string", description = "Table name" },
                                    columnName = new { type = "string", description = "Column name" },
                                    description = new { type = "string", description = "Column description (min 20 characters)" }
                                },
                                required = new string[] { "tableName", "columnName", "description" }
                            }
                        },
                        measures = new
                        {
                            type = "array",
                            description = "Array of measure descriptions to write",
                            items = new
                            {
                                type = "object",
                                properties = new
                                {
                                    tableName = new { type = "string", description = "Table name containing the measure" },
                                    measureName = new { type = "string", description = "Measure name" },
                                    description = new { type = "string", description = "Measure description (min 20 characters)" }
                                },
                                required = new string[] { "tableName", "measureName", "description" }
                            }
                        }
                    },
                    required = new string[] { "confirm" }
                }
            },
            "model.relationshipCreate" => new
            {
                name = "relationship_create",
                description = "[DEPRECATED: use pbi_write_relationship] Creates a new relationship between tables.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        fromTable = new { type = "string", description = "Source table name" },
                        fromColumn = new { type = "string", description = "Source column name" },
                        toTable = new { type = "string", description = "Destination table name" },
                        toColumn = new { type = "string", description = "Destination column name" },
                        cardinality = new { type = "string", description = "Cardinality: OneToOne, OneToMany, ManyToOne, ManyToMany (optional)" },
                        crossFilterDirection = new { type = "string", description = "Cross-filter direction: Single or Both (optional)" },
                        isActive = new { type = "boolean", description = "Whether relationship is active (optional, default: true)" }
                    },
                    required = new string[] { "fromTable", "fromColumn", "toTable", "toColumn" }
                }
            },
            "model.relationshipUpdate" => new
            {
                name = "relationship_update",
                description = "Updates relationship properties (cardinality, crossFilterDirection, isActive).",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        relationshipName = new { type = "string", description = "Relationship name (GUID)" },
                        properties = new
                        {
                            type = "object",
                            description = "Properties to update",
                            properties = new
                            {
                                cardinality = new { type = "string", description = "New cardinality" },
                                crossFilterDirection = new { type = "string", description = "New cross-filter direction" },
                                isActive = new { type = "boolean", description = "Whether relationship is active" }
                            }
                        }
                    },
                    required = new string[] { "relationshipName", "properties" }
                }
            },
            "model.relationshipDelete" => new
            {
                name = "relationship_delete",
                description = "Deletes a relationship. Requires confirmation.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        relationshipName = new { type = "string", description = "Relationship name (GUID)" },
                        confirm = new { type = "boolean", description = "Confirmation flag (required)" }
                    },
                    required = new string[] { "relationshipName", "confirm" }
                }
            },
            "model.partitionList" => new
            {
                name = "partition_list",
                description = "Lists all partitions for a table or all tables in the model.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name (optional - if omitted, lists partitions for all tables)" }
                    },
                    required = new string[] { }
                }
            },
            "model.partitionGet" => new
            {
                name = "partition_get",
                description = "[DEPRECATED: use pbi_read scope:'all' or scope:'raw_dmv'] Gets detailed metadata for a specific partition.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        partition = new { type = "string", description = "Partition name" }
                    },
                    required = new string[] { "table", "partition" }
                }
            },
            "model.partitionGetExpression" => new
            {
                name = "partition_get_expression",
                description = "Gets the full M expression for a partition (raw string, no parsing).",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        partition = new { type = "string", description = "Partition name" },
                        previewLength = new { type = "integer", description = "Optional preview length (truncates expression if longer)" }
                    },
                    required = new string[] { "table", "partition" }
                }
            },
            "model.partitionRefresh" => new
            {
                name = "partition_refresh",
                description = "[DEPRECATED: use pbi_write_table process flag] Refreshes a specific partition. Refresh is engine-owned but NOT guaranteed idempotent.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" },
                        partition = new { type = "string", description = "Partition name" }
                    },
                    required = new string[] { "table", "partition" }
                }
            },
            "model.tableRefresh" => new
            {
                name = "table_refresh",
                description = "[DEPRECATED: use pbi_write_table process flag] Refreshes all partitions in a table. Refresh is engine-owned but NOT guaranteed idempotent.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        table = new { type = "string", description = "Table name" }
                    },
                    required = new string[] { "table" }
                }
            },
            "model.refresh" => new
            {
                name = "model_refresh",
                description = "Refreshes all tables in the model (full model refresh). Refresh is engine-owned but NOT guaranteed idempotent.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.namedExpressionList" => new
            {
                name = "namedexpression_list",
                description = "Lists all Shared M expressions (NamedExpressions) in the model.",
                inputSchema = new
                {
                    type = "object",
                    properties = new { },
                    required = new string[] { }
                }
            },
            "model.namedExpressionGet" => new
            {
                name = "namedexpression_get",
                description = "Gets the full M expression for a NamedExpression.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        name = new { type = "string", description = "NamedExpression name" }
                    },
                    required = new string[] { "name" }
                }
            },
            "model.namedExpressionCreate" => new
            {
                name = "namedexpression_create",
                description = "Creates a new Shared M expression (NamedExpression). Experimental - may invalidate visuals.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        name = new { type = "string", description = "NamedExpression name" },
                        expression = new { type = "string", description = "Power Query M expression" }
                    },
                    required = new string[] { "name", "expression" }
                }
            },
            "model.namedExpressionUpdate" => new
            {
                name = "namedexpression_update",
                description = "Updates an existing Shared M expression. Experimental - may invalidate visuals.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        name = new { type = "string", description = "NamedExpression name" },
                        expression = new { type = "string", description = "Power Query M expression" }
                    },
                    required = new string[] { "name", "expression" }
                }
            },
            "model.namedExpressionDelete" => new
            {
                name = "namedexpression_delete",
                description = "Deletes a Shared M expression. Dependency detection is best-effort only (not exhaustive). Requires confirm=true.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        name = new { type = "string", description = "NamedExpression name" },
                        confirm = new { type = "boolean", description = "Must be true to confirm deletion" }
                    },
                    required = new string[] { "name", "confirm" }
                }
            },
            "graph.infer" => new
            {
                name = "graph_infer",
                description = "Infers a property graph from JSON input with optional lineage hints.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        json = new
                        {
                            description = "Input JSON as object or string.",
                            oneOf = new object[]
                            {
                                new { type = "object" },
                                new { type = "string" }
                            }
                        },
                        document = new
                        {
                            type = "object",
                            description = "Alternative property name for input JSON object."
                        },
                        rootIdentity = new
                        {
                            type = "string",
                            description = "Deterministic identity string for root lineage hash."
                        },
                        hintsName = new
                        {
                            type = "string",
                            description = "Hint file name (for example crystal-rpt-v1)."
                        },
                        hints = new
                        {
                            type = "object",
                            description = "Inline HintFile object."
                        }
                    },
                    required = new string[] { }
                }
            },
            "graph.inferHints" => new
            {
                name = "graph_infer_hints",
                description = "Uses MCP sampling to draft lineage hints from a sample JSON payload.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        sampleJson = new
                        {
                            description = "Sample JSON as object or string.",
                            oneOf = new object[]
                            {
                                new { type = "object" },
                                new { type = "string" }
                            }
                        },
                        json = new
                        {
                            description = "Alias for sampleJson; object or string.",
                            oneOf = new object[]
                            {
                                new { type = "object" },
                                new { type = "string" }
                            }
                        },
                        schemaName = new
                        {
                            type = "string",
                            description = "Name to place in the generated hint payload."
                        }
                    },
                    required = new string[] { }
                }
            },
            "graph.queryLineage" => new
            {
                name = "graph_query_lineage",
                description = "Returns the lineage subgraph around a given lineageId.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        lineageId = new { type = "string", description = "Starting lineage node id." },
                        depth = new { type = "integer", description = "Traversal depth (default 3)." },
                        direction = new { type = "string", @enum = new[] { "upstream", "downstream", "both" } },
                        json = new
                        {
                            description = "Input JSON as object or string.",
                            oneOf = new object[]
                            {
                                new { type = "object" },
                                new { type = "string" }
                            }
                        },
                        document = new { type = "object" },
                        rootIdentity = new { type = "string" },
                        hintsName = new { type = "string" },
                        hints = new { type = "object" }
                    },
                    required = new[] { "lineageId" }
                }
            },
            "crystal.inspect" => new
            {
                name = "crystal_inspect",
                description = "Calls the Crystal sidecar and returns raw CrystalInspectResponse JSON for a .rpt file.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        filePath = new { type = "string", description = "Absolute path to .rpt file." }
                    },
                    required = new[] { "filePath" }
                }
            },
            "crystal.toGraph" => new
            {
                name = "crystal_to_graph",
                description = "One-shot chain: crystal.inspect -> graph.infer -> optional graph.queryLineage.",
                inputSchema = new
                {
                    type = "object",
                    properties = new
                    {
                        filePath = new { type = "string", description = "Absolute path to .rpt file." },
                        lineageNodeId = new { type = "string", description = "Optional lineage node id to slice around." },
                        depth = new { type = "integer", description = "Traversal depth (default 3)." },
                        direction = new { type = "string", @enum = new[] { "upstream", "downstream", "both" } }
                    },
                    required = new[] { "filePath" }
                }
            },
            _ => null
        };
    }

    public string? GetToolNameMapping(string toolName)
    {
        return toolName switch
        {
            "list_ports" => "model.listPorts",
            "connect_model" => "model.connect",
            "test_connection" => "model.testConnection",
            "model_info" => "model.info",
            "pbi_connect" => "pbi.connect",
            "pbi_read" => "pbi.read",
            "pbi_write_table" => "pbi.writeTable",
            "pbi_write_measure" => "pbi.writeMeasure",
            "pbi_write_relationship" => "pbi.writeRelationship",
            "list_capabilities" => "model.listCapabilities",
            "list_tables" => "model.listTables",
            "list_columns" => "model.listColumns",
            "list_measures" => "model.listMeasures",
            "get_measure" => "model.getMeasure",
            "list_relationships" => "model.listRelationships",
            "get_descriptions" => "model.getDescriptions",
            "get_format_strings" => "model.getFormatStrings",
            "get_display_folders" => "model.getDisplayFolders",
            "list_powerquery_expressions" => "model.listPowerQueryExpressions",
            "list_source_tables" => "model.listSourceTables",
            "get_powerquery_expression" => "model.getPowerQueryExpression",
            "validate_powerquery_expression" => "model.validatePowerQueryExpression",
            "update_powerquery_expression" => "model.updatePowerQueryExpression",
            "delete_powerquery_table" => "model.deletePowerQueryTable",
            "validate_dbml" => "model.validateDbml",
            "validate_dax" => "model.validateDax",
            "validate_expression" => "model.validateExpression",
            "get_expression_feedback" => "model.getExpressionFeedback",
            "pre_optimization_health_check" => "model.preOptimizationHealthCheck",
            "generate_optimization_plan" => "model.generateOptimizationPlan",
            "analyze_best_practices" => "model.analyzeBestPractices",
            "enrich_abis_graph" => "model.enrichAbisGraph",
            "analyze_grain" => "model.analyzeGrain",
            "submit_gap_analysis_feedback" => "model.submitGapAnalysisFeedback",
            "json_translation" => "model.jsonTranslation",
            "model_snapshot" => "model.snapshot",
            "analyze_report_pages" => "model.analyzeReport",
            "report_json" => "model.reportJson",
            "report_decode" => "model.reportDecode",
            "report_pbir_to_legacy" => "report.pbirToLegacy",
            "export_model_bim" => "model.exportBim",
            "tmdl_to_model_bim" => "model.tmdlToBim",
            "theme_validate" => "model.themeValidate",
            "report_write_page" => "report.writePage",
            "report_rollback" => "report.rollback",
            "run_dmv" => "model.runDmv",
            "run_dax" => "model.runDax",
            "pbi_profile_columns" => "model.profileColumns",
            "model_compress" => "model.compress",
            "verify_test_fixtures" => "model.verifyTestFixtures",
            "enhance_autodoc_strategic" => "model.enhanceAutodocStrategic",
            "reporting_stream_snapshot" => "reporting.stream.snapshot",
            "reporting_stream_visual_details" => "reporting.stream.visual_details",
            "table_update" => "model.tableUpdate",
            "table_delete" => "model.tableDelete",
            "table_mark_date" => "model.tableMarkDate",
            "get_table_expression" => "model.getTableExpression",
            "table_update_expression" => "model.tableUpdateExpression",
            "column_create" => "model.columnCreate",
            "column_update" => "model.columnUpdate",
            "column_delete" => "model.columnDelete",
            "measure_create" => "model.measureCreate",
            "measure_update" => "model.measureUpdate",
            "measure_delete" => "model.measureDelete",
            "measure_set_format" => "model.measureSetFormat",
            "write_model_descriptions" => "model.writeDescriptions",
            "relationship_create" => "model.relationshipCreate",
            "relationship_update" => "model.relationshipUpdate",
            "relationship_delete" => "model.relationshipDelete",
            "batch_write" => "model.batchWrite",
            "measure_move" => "model.measureMove",
            "relationship_find" => "model.relationshipFind",
            "relationship_activate" => "model.relationshipActivate",
            "relationship_deactivate" => "model.relationshipDeactivate",
            "security_role_list" => "model.securityRoleList",
            "security_role_create" => "model.securityRoleCreate",
            "security_role_update" => "model.securityRoleUpdate",
            "security_role_delete" => "model.securityRoleDelete",
            "security_role_set_filter" => "model.securityRoleSetFilter",
            "security_role_remove_filter" => "model.securityRoleRemoveFilter",
            "export_tmdl" => "model.exportTmdl",
            "export_tmsl" => "model.exportTmsl",
            "export_tmdl_folder" => "model.exportTmdlFolder",
            "import_tmdl_folder" => "model.importTmdlFolder",
            "perspective_list" => "model.perspectiveList",
            "perspective_create" => "model.perspectiveCreate",
            "perspective_delete" => "model.perspectiveDelete",
            "perspective_update" => "model.perspectiveUpdate",
            "perspective_add_members" => "model.perspectiveAddMembers",
            "perspective_remove_members" => "model.perspectiveRemoveMembers",
            "culture_list" => "model.cultureList",
            "culture_create" => "model.cultureCreate",
            "culture_delete" => "model.cultureDelete",
            "translation_set" => "model.translationSet",
            "translation_get" => "model.translationGet",
            "translation_list" => "model.translationList",
            "hierarchy_list" => "model.hierarchyList",
            "hierarchy_create" => "model.hierarchyCreate",
            "hierarchy_update" => "model.hierarchyUpdate",
            "hierarchy_delete" => "model.hierarchyDelete",
            "hierarchy_add_level" => "model.hierarchyAddLevel",
            "hierarchy_remove_level" => "model.hierarchyRemoveLevel",
            "hierarchy_reorder_levels" => "model.hierarchyReorderLevels",
            "trace_start" => "model.traceStart",
            "trace_stop" => "model.traceStop",
            "trace_fetch" => "model.traceFetch",
            "trace_export" => "model.traceExport",
            "transaction_begin" => "model.transactionBegin",
            "transaction_commit" => "model.transactionCommit",
            "transaction_rollback" => "model.transactionRollback",
            "transaction_status" => "model.transactionStatus",
            "model_health" => "model.health",
            "model_diff" => "model.diff",
            "smart_table_create" => "model.smartTableCreate",
            "partition_list" => "model.partitionList",
            "partition_get" => "model.partitionGet",
            "partition_get_expression" => "model.partitionGetExpression",
            "partition_refresh" => "model.partitionRefresh",
            "table_refresh" => "model.tableRefresh",
            "model_refresh" => "model.refresh",
            "namedexpression_list" => "model.namedExpressionList",
            "namedexpression_get" => "model.namedExpressionGet",
            "namedexpression_create" => "model.namedExpressionCreate",
            "namedexpression_update" => "model.namedExpressionUpdate",
            "namedexpression_delete" => "model.namedExpressionDelete",
            "graph_infer" => "graph.infer",
            "graph_infer_hints" => "graph.inferHints",
            "graph_query_lineage" => "graph.queryLineage",
            "crystal_inspect" => "crystal.inspect",
            "crystal_to_graph" => "crystal.toGraph",
            "list_powerbi_instances" => "model.listPorts",
            "connect_to_powerbi" => "model.connect",
            "get_model_info" => "model.info",
            "model_list_ports" => "model.listPorts",
            "model_connect" => "model.connect",
            _ => null
        };
    }

    public string GetReplacementHint(string toolName) => toolName.ToLowerInvariant() switch
    {
        "connect_model" or "test_connection" or "model_info"
            => "pbi_connect",
        "list_tables" or "list_columns" or "list_relationships" or "list_measures"
            or "run_dmv" or "get_powerquery_expression" or "partition_get" or "model_health"
            => "pbi_read",
        "smart_table_create" or "table_update" or "update_powerquery_expression"
            or "table_delete" or "delete_powerquery_table"
            => "pbi_write_table",
        "table_refresh" or "partition_refresh"
            => "model_refresh",
        "measure_create" or "measure_update"
            => "pbi_write_measure",
        "batch_write"
            => "pbi_write_table / pbi_write_measure / pbi_write_relationship",
        "relationship_create"
            => "pbi_write_relationship",
        _ => "the v2 equivalent tool"
    };

    public string? GetToolNameFromCapabilityName(string capabilityName)
    {
        return capabilityName switch
        {
            "model.listPorts" => "list_ports",
            "model.connect" => "connect_model",
            "model.testConnection" => "test_connection",
            "model.info" => "model_info",
            "pbi.connect" => "pbi_connect",
            "pbi.read" => "pbi_read",
            "pbi.writeTable" => "pbi_write_table",
            "pbi.writeMeasure" => "pbi_write_measure",
            "pbi.writeRelationship" => "pbi_write_relationship",
            "model.listCapabilities" => "list_capabilities",
            "model.listTables" => "list_tables",
            "model.listColumns" => "list_columns",
            "model.listMeasures" => "list_measures",
            "model.getMeasure" => "get_measure",
            "model.listRelationships" => "list_relationships",
            "model.getDescriptions" => "get_descriptions",
            "model.getFormatStrings" => "get_format_strings",
            "model.getDisplayFolders" => "get_display_folders",
            "model.listPowerQueryExpressions" => "list_powerquery_expressions",
            "model.listSourceTables" => "list_source_tables",
            "model.getPowerQueryExpression" => "get_powerquery_expression",
            "model.validateExpression" => "validate_expression",
            "model.updatePowerQueryExpression" => "update_powerquery_expression",
            "model.deletePowerQueryTable" => "delete_powerquery_table",
            "model.validateDbml" => "validate_expression",
            "model.validateDax" => "validate_expression",
            "model.getExpressionFeedback" => "validate_expression",
            "model.generateOptimizationPlan" => "generate_optimization_plan",
            "model.runDmv" => "run_dmv",
            "model.runDax" => "run_dax",
            "model.profileColumns" => "pbi_profile_columns",
            "model.enrichAbisGraph" => "enrich_abis_graph",
            "model.analyzeGrain" => "analyze_grain",
            "model.compress" => "model_compress",
            "model.submitGapAnalysisFeedback" => "submit_gap_analysis_feedback",
            "model.jsonTranslation" => "json_translation",
            "model.snapshot" => "model_snapshot",
            "model.analyzeReport" => "analyze_report_pages",
            "model.reportJson" => "report_json",
            "model.reportDecode" => "report_decode",
            "report.pbirToLegacy" => "report_pbir_to_legacy",
            "model.exportBim" => "export_model_bim",
            "model.tmdlToBim" => "tmdl_to_model_bim",
            "model.themeValidate" => "theme_validate",
            "report.writePage" => "report_write_page",
            "report.rollback" => "report_rollback",
            "model.verifyTestFixtures" => "verify_test_fixtures",
            "model.enhanceAutodocStrategic" => "enhance_autodoc_strategic",
            "reporting.stream.snapshot" => "reporting_stream_snapshot",
            "reporting.stream.visual_details" => "reporting_stream_visual_details",
            "model.tableUpdate" => "table_update",
            "model.tableDelete" => "table_delete",
            "model.tableMarkDate" => "table_mark_date",
            "model.getTableExpression" => "get_table_expression",
            "model.tableUpdateExpression" => "table_update_expression",
            "model.columnCreate" => "column_create",
            "model.columnUpdate" => "column_update",
            "model.columnDelete" => "column_delete",
            "model.measureCreate" => "measure_create",
            "model.measureUpdate" => "measure_update",
            "model.measureDelete" => "measure_delete",
            "model.measureSetFormat" => "measure_set_format",
            "model.writeDescriptions" => "write_model_descriptions",
            "model.relationshipCreate" => "relationship_create",
            "model.relationshipUpdate" => "relationship_update",
            "model.relationshipDelete" => "relationship_delete",
            "model.batchWrite" => "batch_write",
            "model.measureMove" => "measure_move",
            "model.relationshipFind" => "relationship_find",
            "model.relationshipActivate" => "relationship_activate",
            "model.relationshipDeactivate" => "relationship_deactivate",
            "model.securityRoleList" => "security_role_list",
            "model.securityRoleCreate" => "security_role_create",
            "model.securityRoleUpdate" => "security_role_update",
            "model.securityRoleDelete" => "security_role_delete",
            "model.securityRoleSetFilter" => "security_role_set_filter",
            "model.securityRoleRemoveFilter" => "security_role_remove_filter",
            "model.exportTmdl" => "export_tmdl",
            "model.exportTmsl" => "export_tmsl",
            "model.exportTmdlFolder" => "export_tmdl_folder",
            "model.importTmdlFolder" => "import_tmdl_folder",
            "model.perspectiveList" => "perspective_list",
            "model.perspectiveCreate" => "perspective_create",
            "model.perspectiveDelete" => "perspective_delete",
            "model.perspectiveUpdate" => "perspective_update",
            "model.perspectiveAddMembers" => "perspective_add_members",
            "model.perspectiveRemoveMembers" => "perspective_remove_members",
            "model.cultureList" => "culture_list",
            "model.cultureCreate" => "culture_create",
            "model.cultureDelete" => "culture_delete",
            "model.translationSet" => "translation_set",
            "model.translationGet" => "translation_get",
            "model.translationList" => "translation_list",
            "model.hierarchyList" => "hierarchy_list",
            "model.hierarchyCreate" => "hierarchy_create",
            "model.hierarchyUpdate" => "hierarchy_update",
            "model.hierarchyDelete" => "hierarchy_delete",
            "model.hierarchyAddLevel" => "hierarchy_add_level",
            "model.hierarchyRemoveLevel" => "hierarchy_remove_level",
            "model.hierarchyReorderLevels" => "hierarchy_reorder_levels",
            "model.traceStart" => "trace_start",
            "model.traceStop" => "trace_stop",
            "model.traceFetch" => "trace_fetch",
            "model.traceExport" => "trace_export",
            "model.transactionBegin" => "transaction_begin",
            "model.transactionCommit" => "transaction_commit",
            "model.transactionRollback" => "transaction_rollback",
            "model.transactionStatus" => "transaction_status",
            "model.health" => "model_health",
            "model.diff" => "model_diff",
            "model.smartTableCreate" => "smart_table_create",
            "model.partitionList" => "partition_list",
            "model.partitionGet" => "partition_get",
            "model.partitionGetExpression" => "partition_get_expression",
            "model.partitionRefresh" => "partition_refresh",
            "model.tableRefresh" => "table_refresh",
            "model.refresh" => "model_refresh",
            "model.namedExpressionList" => "namedexpression_list",
            "model.namedExpressionGet" => "namedexpression_get",
            "model.namedExpressionCreate" => "namedexpression_create",
            "model.namedExpressionUpdate" => "namedexpression_update",
            "model.namedExpressionDelete" => "namedexpression_delete",
            "graph.infer" => "graph_infer",
            "graph.inferHints" => "graph_infer_hints",
            "graph.queryLineage" => "graph_query_lineage",
            "crystal.inspect" => "crystal_inspect",
            "crystal.toGraph" => "crystal_to_graph",
            _ => null
        };
    }
}

