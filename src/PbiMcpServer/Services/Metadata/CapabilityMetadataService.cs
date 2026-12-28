using System.Collections.Generic;
using System.Linq;

namespace PbiMcpServer.Services.Metadata;

/// <summary>
/// Provides metadata about all MCP capabilities for discovery and exploration
/// </summary>
public class CapabilityMetadataService
{
    /// <summary>
    /// Gets all capability metadata, optionally filtered by category and status
    /// </summary>
    public CapabilityListResult GetCapabilities(string? category = null, string? status = null)
    {
        var allCapabilities = GetAllCapabilities()
            .ToList();
        
        var filtered = allCapabilities.AsEnumerable();
        
        if (!string.IsNullOrEmpty(category) && category != "all")
        {
            filtered = filtered.Where(c => c.Category == category);
        }
        
        if (!string.IsNullOrEmpty(status) && status != "all")
        {
            filtered = filtered.Where(c => c.Status == status);
        }
        
        var capabilities = filtered.ToList();
        
        var categories = capabilities
            .GroupBy(c => c.Category)
            .ToDictionary(
                g => g.Key,
                g => new CategorySummary
                {
                    Count = g.Count(),
                    Description = GetCategoryDescription(g.Key)
                }
            );
        
        var summary = new CapabilitySummary
        {
            Total = allCapabilities.Count,
            Implemented = allCapabilities.Count(c => c.Status == "implemented"),
            Planned = allCapabilities.Count(c => c.Status == "planned"),
            Deprecated = allCapabilities.Count(c => c.Status == "deprecated"),
            Alpha = allCapabilities.Count(c => c.Status == "alpha")
        };
        
        return new CapabilityListResult
        {
            Capabilities = capabilities,
            Categories = categories,
            Summary = summary
        };
    }
    
    private string GetCategoryDescription(string category)
    {
        return category switch
        {
            "model" => "Model metadata and structure operations",
            "report" => "Report and visual inspection operations",
            "write" => "Write operations for tables, columns, measures, relationships",
            "analysis" => "Analysis and lineage operations",
            "powerquery" => "Power Query M expression operations",
            "connection" => "Connection and discovery operations",
            "other" => "Other utility operations",
            _ => "Unknown category"
        };
    }
    
    private List<CapabilityInfo> GetAllCapabilities()
    {
        return new List<CapabilityInfo>
        {
            // Connection capabilities
            new CapabilityInfo
            {
                Name = "list_ports",
                Type = "tool",
                Category = "connection",
                Status = "implemented",
                Description = "Discover all active Power BI Desktop workspaces and their Analysis Services ports",
                Required = false,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "connect_model",
                Type = "tool",
                Category = "connection",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_connect. Formerly: connects the MCP server to a Power BI Desktop model",
                Required = true,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "server", Type = "string", Required = false, Description = "Server address (optional, auto-discovers if omitted)" }
                }
            },
            new CapabilityInfo
            {
                Name = "test_connection",
                Type = "tool",
                Category = "connection",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_connect. Formerly: tests the connection to Power BI Desktop Analysis Services instance.",
                Required = true,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "model_info",
                Type = "tool",
                Category = "connection",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_connect. Formerly: returns current connection state",
                Required = true,
                Arguments = new List<ArgumentInfo>()
            },
            
            // Model read capabilities
            new CapabilityInfo
            {
                Name = "list_tables",
                Type = "tool",
                Category = "model",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_read (scope: \"tables\"). Formerly: returns metadata for all tables in the connected Power BI model",
                Required = true,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "list_columns",
                Type = "tool",
                Category = "model",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_read (scope: \"columns\"). Formerly: lists columns for a given table",
                Required = true,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Name of the table" }
                }
            },
            new CapabilityInfo
            {
                Name = "list_measures",
                Type = "tool",
                Category = "model",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_read (scope: \"measures\"). Formerly: returns all measures with full metadata from the connected Power BI model",
                Required = true,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "get_measure",
                Type = "tool",
                Category = "model",
                Status = "implemented",
                Description = "Returns the full definition of a single measure",
                Required = true,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Name of the measure" },
                    new ArgumentInfo { Name = "table", Type = "string", Required = false, Description = "Name of the table (optional)" }
                }
            },
            new CapabilityInfo
            {
                Name = "list_relationships",
                Type = "tool",
                Category = "model",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_read (scope: \"relationships\"). Formerly: returns all model relationships with full metadata",
                Required = false,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "get_descriptions",
                Type = "tool",
                Category = "model",
                Status = "implemented",
                Description = "Retrieves descriptions for tables, columns, and measures",
                Required = true,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "get_format_strings",
                Type = "tool",
                Category = "model",
                Status = "implemented",
                Description = "Retrieves formatting metadata for measures and columns",
                Required = true,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "get_display_folders",
                Type = "tool",
                Category = "model",
                Status = "implemented",
                Description = "Returns the entire display folder tree from the model",
                Required = true,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "get_table_expression",
                Type = "tool",
                Category = "model",
                Status = "implemented",
                Description = "Returns the DAX expression of a calculated table",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Name of the table" }
                }
            },
            
            // Write capabilities
            new CapabilityInfo
            {
                Name = "table_update",
                Type = "tool",
                Category = "write",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_table (action: \"upsert\"). Formerly: updates table properties",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "properties", Type = "object", Required = true, Description = "Properties to update" }
                }
            },
            new CapabilityInfo
            {
                Name = "table_delete",
                Type = "tool",
                Category = "write",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_table (action: \"delete\"). Formerly: deletes a table from the model",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "confirm", Type = "boolean", Required = false, Description = "Confirmation flag" }
                }
            },
            new CapabilityInfo
            {
                Name = "column_create",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Creates a new column in a table",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Column name" },
                    new ArgumentInfo { Name = "dataType", Type = "string", Required = true, Description = "Data type" },
                    new ArgumentInfo { Name = "expression", Type = "string", Required = false, Description = "DAX expression for calculated column" },
                    new ArgumentInfo { Name = "description", Type = "string", Required = false, Description = "Column description" },
                    new ArgumentInfo { Name = "isHidden", Type = "boolean", Required = false, Description = "Whether column is hidden (defaults to false)" }
                }
            },
            new CapabilityInfo
            {
                Name = "column_update",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Updates column properties",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "column", Type = "string", Required = true, Description = "Column name" },
                    new ArgumentInfo { Name = "properties", Type = "object", Required = true, Description = "Properties to update" }
                }
            },
            new CapabilityInfo
            {
                Name = "column_delete",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Deletes a column from a table",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "column", Type = "string", Required = true, Description = "Column name" },
                    new ArgumentInfo { Name = "confirm", Type = "boolean", Required = false, Description = "Confirmation flag" }
                }
            },
            new CapabilityInfo
            {
                Name = "measure_create",
                Type = "tool",
                Category = "write",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_measure. Formerly: creates a new measure with DAX expression",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Measure name" },
                    new ArgumentInfo { Name = "expression", Type = "string", Required = true, Description = "DAX expression" },
                    new ArgumentInfo { Name = "formatString", Type = "string", Required = false, Description = "Format string" },
                    new ArgumentInfo { Name = "description", Type = "string", Required = false, Description = "Measure description" },
                    new ArgumentInfo { Name = "displayFolder", Type = "string", Required = false, Description = "Display folder path" },
                    new ArgumentInfo { Name = "isHidden", Type = "boolean", Required = false, Description = "Whether measure is hidden (defaults to false)" }
                }
            },
            new CapabilityInfo
            {
                Name = "measure_update",
                Type = "tool",
                Category = "write",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_measure. Formerly: updates measure properties",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Measure name" },
                    new ArgumentInfo { Name = "properties", Type = "object", Required = true, Description = "Properties to update" }
                }
            },
            new CapabilityInfo
            {
                Name = "measure_delete",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Deletes a measure",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Measure name" },
                    new ArgumentInfo { Name = "confirm", Type = "boolean", Required = false, Description = "Confirmation flag" }
                }
            },
            new CapabilityInfo
            {
                Name = "relationship_create",
                Type = "tool",
                Category = "write",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_relationship. Formerly: creates a new relationship between tables",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "fromTable", Type = "string", Required = true, Description = "Source table" },
                    new ArgumentInfo { Name = "fromColumn", Type = "string", Required = true, Description = "Source column" },
                    new ArgumentInfo { Name = "toTable", Type = "string", Required = true, Description = "Destination table" },
                    new ArgumentInfo { Name = "toColumn", Type = "string", Required = true, Description = "Destination column" }
                }
            },
            new CapabilityInfo
            {
                Name = "relationship_update",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Updates relationship properties",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "relationshipName", Type = "string", Required = true, Description = "Relationship name (GUID)" },
                    new ArgumentInfo { Name = "properties", Type = "object", Required = true, Description = "Properties to update" }
                }
            },
            new CapabilityInfo
            {
                Name = "relationship_delete",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Deletes a relationship",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "relationshipName", Type = "string", Required = true, Description = "Relationship name (GUID)" },
                    new ArgumentInfo { Name = "confirm", Type = "boolean", Required = false, Description = "Confirmation flag" }
                }
            },
            
            // Power Query capabilities
            new CapabilityInfo
            {
                Name = "list_powerquery_expressions",
                Type = "tool",
                Category = "powerquery",
                Status = "implemented",
                Description = "Returns all Power Query M expressions from the model",
                Required = false,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "list_source_tables",
                Type = "tool",
                Category = "powerquery",
                Status = "implemented",
                Description = "Returns distinct source tables extracted from Power Query M expressions with Power BI to source mapping",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "includeMExpressionSnippet", Type = "boolean", Required = false, Description = "Include matched M expression snippet for debugging" },
                    new ArgumentInfo { Name = "includeCalculatedTables", Type = "boolean", Required = false, Description = "Include calculated and measure-group tables with no external source" },
                    new ArgumentInfo { Name = "includeColumnMappings", Type = "boolean", Required = false, Description = "Include column rename mappings when detected in M expressions" }
                }
            },
            new CapabilityInfo
            {
                Name = "get_powerquery_expression",
                Type = "tool",
                Category = "powerquery",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_read (scope: \"m_expression\"). Formerly: returns the Power Query M expression for a specific table",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" }
                }
            },
            new CapabilityInfo
            {
                Name = "update_powerquery_expression",
                Type = "tool",
                Category = "powerquery",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_table. Formerly: updates the Power Query M expression for an existing table",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "expression", Type = "string", Required = true, Description = "New M expression" }
                }
            },
            new CapabilityInfo
            {
                Name = "delete_powerquery_table",
                Type = "tool",
                Category = "powerquery",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_table (action: \"delete\"). Formerly: deletes a Power Query table from the model",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "confirm", Type = "boolean", Required = true, Description = "Must be true to confirm deletion" }
                }
            },
            
            // Report capabilities
            new CapabilityInfo
            {
                Name = "analyze_report_pages",
                Type = "tool",
                Category = "report",
                Status = "implemented",
                Description = "Analyzes Power BI report pages and visuals directly from the report files (report.json or PBIR). Returns page structure, visual types, canvas positions, and entity usage. Provide report_json_path or let the tool auto-resolve from the active workspace.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "report_json_path", Type = "string", Required = false, Description = "Full path to report.json (e.g. C:\\...\\MyReport.Report\\report.json), the <Name>.Report folder or the .pbip file. Auto-resolved from active workspace if omitted." },
                    new ArgumentInfo { Name = "detail_level", Type = "string", Required = false, Description = "summary | detailed (default: summary). Use 'detailed' to include per-visual canvas positions and sizes." },
                    new ArgumentInfo { Name = "page_filter", Type = "string", Required = false, Description = "Filter output to a specific page by name or ID." }
                }
            },
            new CapabilityInfo
            {
                Name = "validate_expression",
                Type = "tool",
                Category = "analysis",
                Status = "deprecated",
                Description = "[NOT REGISTERED - not callable] This capability was removed from this server (moved to the ABIS Core MCP tool family). Formerly: validates DAX, Power Query M, or DBML expressions with optional feedback.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "expression", Type = "string", Required = true, Description = "Expression to validate." },
                    new ArgumentInfo { Name = "type", Type = "string", Required = false, Description = "dax | powerquery | dbml (auto-detected if omitted)" },
                    new ArgumentInfo { Name = "dax_type", Type = "string", Required = false, Description = "For DAX only: measure | column | table" },
                    new ArgumentInfo { Name = "include_feedback", Type = "boolean", Required = false, Description = "Include suggestions and warnings (default true)" }
                }
            },
            new CapabilityInfo
            {
                Name = "run_dmv",
                Type = "tool",
                Category = "analysis",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_read (scope: \"raw_dmv\"). Formerly: executes DMV queries for VertiPaq storage statistics and tabular model metadata.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "query", Type = "string", Required = false, Description = "Custom DMV query (e.g., 'SELECT * FROM $SYSTEM.DISCOVER_STORAGE_TABLES'). No WHERE/ORDER BY/TOP support." },
                    new ArgumentInfo { Name = "preset", Type = "string", Required = false, Description = "Predefined preset: 'tables', 'columns', 'model_summary', 'relationships', 'segments', 'tm_tables', 'tm_columns', 'tm_measures', 'tm_relationships', 'tm_partitions'" }
                }
            },
            new CapabilityInfo
            {
                Name = "run_dax",
                Type = "tool",
                Category = "analysis",
                Status = "implemented",
                Description = "Executes DAX queries against the connected Power BI model. Queries must start with EVALUATE or DEFINE.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "query", Type = "string", Required = true, Description = "DAX query to execute. Must start with EVALUATE or DEFINE." },
                    new ArgumentInfo { Name = "maxRows", Type = "integer", Required = false, Description = "Maximum rows to return (default 1000, max 10000)." }
                }
            },
            new CapabilityInfo
            {
                Name = "pbi_profile_columns",
                Type = "tool",
                Category = "analysis",
                Status = "implemented",
                Description = "Batch profiles multiple tables by sampling rows and inferring data types. More efficient than calling run_dax repeatedly.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "tables", Type = "array", Required = true, Description = "List of table names to profile" },
                    new ArgumentInfo { Name = "topN", Type = "integer", Required = false, Description = "Number of rows to sample per table (default 5, max 1000)" },
                    new ArgumentInfo { Name = "maxColumnsPerTable", Type = "integer", Required = false, Description = "Max columns to profile per table (default 50)" },
                    new ArgumentInfo { Name = "includeTablePreview", Type = "boolean", Required = false, Description = "Include raw row data in response (default false)" }
                }
            },
            new CapabilityInfo
            {
                Name = "generate_optimization_plan",
                Type = "tool",
                Category = "analysis",
                Status = "deprecated",
                Description = "[NOT REGISTERED - not callable] This capability was removed from this server (moved to the ABIS Core MCP tool family). Formerly: generates a safe SelectColumns optimization plan.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Target table name for optimization." },
                    new ArgumentInfo { Name = "keepColumns", Type = "array", Required = false, Description = "Optional list of columns to keep (FK columns auto-added first)." }
                }
            },
            new CapabilityInfo
            {
                Name = "model_compress",
                Type = "tool",
                Category = "analysis",
                Status = "deprecated",
                Description = "[NOT REGISTERED - not callable] This capability was removed from this server (moved to the ABIS Core MCP tool family). Formerly: unified model compression orchestrator for discovery, unused detection, and plan generation.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "action", Type = "string", Required = false, Description = "analyze | plan | generate_mcode (default analyze)" },
                    new ArgumentInfo { Name = "table", Type = "string", Required = false, Description = "Table name for generate_mcode action" },
                    new ArgumentInfo { Name = "output_format", Type = "string", Required = false, Description = "minimal | summary | detailed. For minimal, returns markdown table as primary output." },
                    new ArgumentInfo { Name = "limit", Type = "integer", Required = false, Description = "Maximum number of tables to return. If not specified, returns all tables." }
                }
            },
            new CapabilityInfo
            {
                Name = "analyze_best_practices",
                Type = "tool",
                Category = "analysis",
                Status = "implemented",
                Description = "Evaluates the connected Power BI model against Microsoft BPA rules (microsoft/Analysis-Services BPARules.json). Returns a numeric quality score (0–100), letter grade (A–F), and categorized violations with severity 1–5. Covers Performance, DAX Expressions, Error Prevention, Maintenance, Naming Conventions, and Formatting. Keywords: best practices BPA quality score DAX PowerQuery",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "output_format", Type = "string", Required = false, Description = "summary (default) | detailed. 'detailed' includes full descriptions and all violation metadata." },
                    new ArgumentInfo { Name = "min_severity", Type = "string", Required = false, Description = "Filter to minimum severity 1–5 (1=Low, 2=Minor, 3=Important, 4=Critical, 5=Blocker)" },
                    new ArgumentInfo { Name = "category", Type = "string", Required = false, Description = "Filter to BPA category: Performance | DAX Expressions | Formatting | Maintenance | Naming Conventions | Error Prevention" }
                }
            },
            new CapabilityInfo
            {
                Name = "enrich_abis_graph",
                Type = "tool",
                Category = "analysis",
                Status = "implemented",
                Description = "ABIS-only: writes DMV stats, classifications, TOM descriptions, BPA suggestions, DAX distinct samples, and measure scalars to ABIS graph nodes. Registered only when ABIS bridge is healthy at server startup. If workspace is unknown, call abis_list_workspaces first and select workspace/graph before calling. Missing workspace/graph context returns hard error (no fallback).",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "includes", Type = "array", Required = false, Description = "Feature keys: model_summary, dmv_table_stats, dmv_column_stats, classifications, descriptions, bpa_violations, dax_distinct_samples, measure_scalar_values." },
                    new ArgumentInfo { Name = "max_distinct_columns_total", Type = "integer", Required = false, Description = "Cap for DISTINCT column sampling (default 500, max 5000)." },
                    new ArgumentInfo { Name = "distinct_values_per_column", Type = "integer", Required = false, Description = "TOPN size per VALUES (default 50)." },
                    new ArgumentInfo { Name = "max_measures_scalar", Type = "integer", Required = false, Description = "Max measures for scalar evaluation (default 30)." },
                    new ArgumentInfo { Name = "max_column_dmv_nodes", Type = "integer", Required = false, Description = "Max column nodes for DMV payload (default 120)." },
                }
            },
            new CapabilityInfo
            {
                Name = "analyze_grain",
                Type = "tool",
                Category = "analysis",
                Status = "deprecated",
                Description = "[NOT REGISTERED - not callable] This capability was removed from this server (moved to the ABIS Core MCP tool family; see the removal note in Program.cs). Formerly: analyzes grain (column cardinality) for all tables.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = false, Description = "Optional: analyze a specific table only." },
                    new ArgumentInfo { Name = "output_format", Type = "string", Required = false, Description = "Output format: json | markdown (default: json)." }
                }
            },
            new CapabilityInfo
            {
                Name = "validate_dbml",
                Type = "tool",
                Category = "analysis",
                Status = "deprecated",
                Description = "[NOT REGISTERED - not callable] This capability was removed from this server (moved to the ABIS Core MCP tool family). Formerly: validates DBML format syntax.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "dbml", Type = "string", Required = true, Description = "DBML content to validate" }
                }
            },
            
            // Partition capabilities
            new CapabilityInfo
            {
                Name = "partition_list",
                Type = "tool",
                Category = "model",
                Status = "implemented",
                Description = "Lists all partitions for a table or all tables",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = false, Description = "Table name (optional)" }
                }
            },
            new CapabilityInfo
            {
                Name = "partition_get",
                Type = "tool",
                Category = "model",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_read. Formerly: gets detailed metadata for a specific partition",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "partition", Type = "string", Required = true, Description = "Partition name" }
                }
            },
            new CapabilityInfo
            {
                Name = "partition_refresh",
                Type = "tool",
                Category = "model",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by model_refresh. Formerly: refreshes a specific partition",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "partition", Type = "string", Required = true, Description = "Partition name" }
                }
            },
            new CapabilityInfo
            {
                Name = "table_refresh",
                Type = "tool",
                Category = "model",
                Status = "deprecated",
                Description = "[REMOVED - blocked from tools/list, not callable] Replaced by model_refresh. Formerly: refreshes all partitions in a table",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" }
                }
            },
            new CapabilityInfo
            {
                Name = "model_refresh",
                Type = "tool",
                Category = "model",
                Status = "implemented",
                Description = "Refreshes all tables in the model",
                Required = false,
                Arguments = new List<ArgumentInfo>()
            },
            
            // NamedExpression capabilities
            new CapabilityInfo
            {
                Name = "namedexpression_list",
                Type = "tool",
                Category = "powerquery",
                Status = "implemented",
                Description = "Lists all Shared M expressions in the model",
                Required = false,
                Arguments = new List<ArgumentInfo>()
            },
            new CapabilityInfo
            {
                Name = "namedexpression_get",
                Type = "tool",
                Category = "powerquery",
                Status = "implemented",
                Description = "Gets the full M expression for a NamedExpression",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "NamedExpression name" }
                }
            },
            new CapabilityInfo
            {
                Name = "namedexpression_create",
                Type = "tool",
                Category = "powerquery",
                Status = "implemented",
                Description = "Creates a new Shared M expression",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "NamedExpression name" },
                    new ArgumentInfo { Name = "expression", Type = "string", Required = true, Description = "Power Query M expression" }
                }
            },
            new CapabilityInfo
            {
                Name = "namedexpression_update",
                Type = "tool",
                Category = "powerquery",
                Status = "implemented",
                Description = "Updates an existing Shared M expression",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "NamedExpression name" },
                    new ArgumentInfo { Name = "expression", Type = "string", Required = true, Description = "Power Query M expression" }
                }
            },
            new CapabilityInfo
            {
                Name = "namedexpression_delete",
                Type = "tool",
                Category = "powerquery",
                Status = "implemented",
                Description = "Deletes a Shared M expression",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "NamedExpression name" },
                    new ArgumentInfo { Name = "confirm", Type = "boolean", Required = true, Description = "Must be true to confirm deletion" }
                }
            },
            
            // Other capabilities
            new CapabilityInfo
            {
                Name = "json_translation",
                Type = "tool",
                Category = "other",
                Status = "deprecated",
                Description = "[NOT REGISTERED - not callable] This capability was removed from this server. Formerly: translates JSON to MCP tool format and vice versa.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "operation", Type = "string", Required = true, Description = "Operation type" },
                    new ArgumentInfo { Name = "data", Type = "any", Required = true, Description = "Data to translate" }
                }
            },
            new CapabilityInfo
            {
                Name = "model_snapshot",
                Type = "tool",
                Category = "other",
                Status = "planned",
                Description = "[NOT REGISTERED - not callable yet, despite the 'alpha' status this entry previously claimed] Would create a persistent snapshot of the Power BI model and/or report metadata. For model comparisons today, use model_diff instead.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "include", Type = "array", Required = false, Description = "Components to include: 'model' and/or 'report'" }
                }
            },
            new CapabilityInfo
            {
                Name = "table_mark_date",
                Type = "tool",
                Category = "model",
                Status = "implemented",
                Description = "Marks a table as a date table for time intelligence functions",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "dateColumn", Type = "string", Required = false, Description = "Primary date column name" }
                }
            },
            new CapabilityInfo
            {
                Name = "table_update_expression",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Updates the DAX expression of a calculated table",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "expression", Type = "string", Required = true, Description = "New DAX table expression" }
                }
            },
            new CapabilityInfo
            {
                Name = "write_model_descriptions",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Writes descriptions to the Power BI model using explicit inputs or autogenerated descriptions from the persisted autodoc context.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "confirm", Type = "boolean", Required = true, Description = "Must be true to execute the write operation" },
                    new ArgumentInfo { Name = "overwriteExisting", Type = "boolean", Required = false, Description = "If true, overwrite existing descriptions; if false, only fill empty descriptions" },
                    new ArgumentInfo { Name = "workspaceId", Type = "string", Required = false, Description = "Workspace ID used to load generated descriptions from persisted autodoc context when explicit descriptions are not provided" },
                    new ArgumentInfo { Name = "tables", Type = "array", Required = false, Description = "Table descriptions to write" },
                    new ArgumentInfo { Name = "columns", Type = "array", Required = false, Description = "Column descriptions to write" },
                    new ArgumentInfo { Name = "measures", Type = "array", Required = false, Description = "Measure descriptions to write" }
                }
            },
            new CapabilityInfo
            {
                Name = "measure_set_format",
                Type = "tool",
                Category = "write",
                Status = "implemented",
                Description = "Sets or updates the format string for a measure",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" },
                    new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Measure name" },
                    new ArgumentInfo { Name = "formatString", Type = "string", Required = true, Description = "Format string" }
                }
            },
            new CapabilityInfo { Name = "batch_write", Type = "tool", Category = "write", Status = "deprecated", Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_table / pbi_write_measure / pbi_write_relationship. Formerly: runs mixed write operations in one transactional request.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "operations", Type = "array", Required = true, Description = "Operations array" }, new ArgumentInfo { Name = "useTransaction", Type = "boolean", Required = false, Description = "Save once at end" }, new ArgumentInfo { Name = "continueOnError", Type = "boolean", Required = false, Description = "Continue after failures" } } },
            new CapabilityInfo { Name = "measure_move", Type = "tool", Category = "write", Status = "implemented", Description = "Moves measure between tables.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Measure name" }, new ArgumentInfo { Name = "fromTable", Type = "string", Required = true, Description = "Source table" }, new ArgumentInfo { Name = "toTable", Type = "string", Required = true, Description = "Target table" } } },
            new CapabilityInfo { Name = "relationship_find", Type = "tool", Category = "write", Status = "implemented", Description = "Finds relationships involving a table.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" } } },
            new CapabilityInfo { Name = "relationship_activate", Type = "tool", Category = "write", Status = "implemented", Description = "Activates a relationship.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Relationship name" } } },
            new CapabilityInfo { Name = "relationship_deactivate", Type = "tool", Category = "write", Status = "implemented", Description = "Deactivates a relationship.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Relationship name" } } },
            new CapabilityInfo { Name = "security_role_list", Type = "tool", Category = "write", Status = "implemented", Description = "Lists model roles and RLS filters.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "security_role_create", Type = "tool", Category = "write", Status = "implemented", Description = "Creates a model role.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Role name" } } },
            new CapabilityInfo { Name = "security_role_update", Type = "tool", Category = "write", Status = "implemented", Description = "Updates role metadata.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Role name" }, new ArgumentInfo { Name = "properties", Type = "object", Required = true, Description = "Properties to update" } } },
            new CapabilityInfo { Name = "security_role_delete", Type = "tool", Category = "write", Status = "implemented", Description = "Deletes a model role.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Role name" }, new ArgumentInfo { Name = "confirm", Type = "boolean", Required = true, Description = "Delete confirmation" } } },
            new CapabilityInfo { Name = "security_role_set_filter", Type = "tool", Category = "write", Status = "implemented", Description = "Sets role table filter expression.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "role", Type = "string", Required = true, Description = "Role name" }, new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" }, new ArgumentInfo { Name = "filterExpression", Type = "string", Required = true, Description = "RLS expression" } } },
            new CapabilityInfo { Name = "security_role_remove_filter", Type = "tool", Category = "write", Status = "implemented", Description = "Removes role table filter expression.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "role", Type = "string", Required = true, Description = "Role name" }, new ArgumentInfo { Name = "table", Type = "string", Required = true, Description = "Table name" } } },
            new CapabilityInfo { Name = "export_tmdl", Type = "tool", Category = "other", Status = "implemented", Description = "Exports model/object metadata to file.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "export_model_bim", Type = "tool", Category = "other", Status = "implemented", Description = "Saves the model open in Power BI Desktop as model.bim.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "tmdl_to_model_bim", Type = "tool", Category = "other", Status = "implemented", Description = "Converts a model saved as TMDL into model.bim. No connection to Power BI Desktop needed.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "report_pbir_to_legacy", Type = "tool", Category = "report", Status = "implemented", Description = "Converts a PBIR report into a single report.json, for programs that only read that layout.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "export_tmsl", Type = "tool", Category = "other", Status = "implemented", Description = "Exports TMSL to file.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "export_tmdl_folder", Type = "tool", Category = "other", Status = "implemented", Description = "Exports full model to TMDL folder.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "import_tmdl_folder", Type = "tool", Category = "other", Status = "implemented", Description = "Imports model from TMDL folder.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "folderPath", Type = "string", Required = true, Description = "Source folder" } } },
            new CapabilityInfo { Name = "perspective_list", Type = "tool", Category = "write", Status = "implemented", Description = "Lists perspectives.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "perspective_create", Type = "tool", Category = "write", Status = "implemented", Description = "Creates perspective.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Perspective name" } } },
            new CapabilityInfo { Name = "perspective_delete", Type = "tool", Category = "write", Status = "implemented", Description = "Deletes perspective.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Perspective name" } } },
            new CapabilityInfo { Name = "perspective_update", Type = "tool", Category = "write", Status = "implemented", Description = "Updates perspective.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Perspective name" }, new ArgumentInfo { Name = "properties", Type = "object", Required = true, Description = "Properties" } } },
            new CapabilityInfo { Name = "perspective_add_members", Type = "tool", Category = "write", Status = "implemented", Description = "Adds members to perspective.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "perspective", Type = "string", Required = true, Description = "Perspective name" } } },
            new CapabilityInfo { Name = "perspective_remove_members", Type = "tool", Category = "write", Status = "implemented", Description = "Removes members from perspective.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "perspective", Type = "string", Required = true, Description = "Perspective name" } } },
            new CapabilityInfo { Name = "culture_list", Type = "tool", Category = "write", Status = "implemented", Description = "Lists cultures.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "culture_create", Type = "tool", Category = "write", Status = "implemented", Description = "Creates culture.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Culture code" } } },
            new CapabilityInfo { Name = "culture_delete", Type = "tool", Category = "write", Status = "implemented", Description = "Deletes culture.", Required = false, Arguments = new List<ArgumentInfo> { new ArgumentInfo { Name = "name", Type = "string", Required = true, Description = "Culture code" } } },
            new CapabilityInfo { Name = "translation_set", Type = "tool", Category = "write", Status = "implemented", Description = "Sets object translations.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "translation_get", Type = "tool", Category = "write", Status = "implemented", Description = "Gets translations.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "translation_list", Type = "tool", Category = "write", Status = "implemented", Description = "Lists translations.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "hierarchy_list", Type = "tool", Category = "write", Status = "implemented", Description = "Lists hierarchies.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "hierarchy_create", Type = "tool", Category = "write", Status = "implemented", Description = "Creates hierarchy.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "hierarchy_update", Type = "tool", Category = "write", Status = "implemented", Description = "Updates hierarchy.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "hierarchy_delete", Type = "tool", Category = "write", Status = "implemented", Description = "Deletes hierarchy.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "hierarchy_add_level", Type = "tool", Category = "write", Status = "implemented", Description = "Adds hierarchy level.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "hierarchy_remove_level", Type = "tool", Category = "write", Status = "implemented", Description = "Removes hierarchy level.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "hierarchy_reorder_levels", Type = "tool", Category = "write", Status = "implemented", Description = "Reorders hierarchy levels.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "trace_start", Type = "tool", Category = "analysis", Status = "implemented", Description = "Starts trace capture.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "trace_stop", Type = "tool", Category = "analysis", Status = "implemented", Description = "Stops trace capture.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "trace_fetch", Type = "tool", Category = "analysis", Status = "implemented", Description = "Fetches trace rows.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "trace_export", Type = "tool", Category = "analysis", Status = "implemented", Description = "Exports trace rows.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "transaction_begin", Type = "tool", Category = "write", Status = "implemented", Description = "Begins a transaction.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "transaction_commit", Type = "tool", Category = "write", Status = "implemented", Description = "Commits transaction.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "transaction_rollback", Type = "tool", Category = "write", Status = "implemented", Description = "Rolls back transaction.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "transaction_status", Type = "tool", Category = "write", Status = "implemented", Description = "Shows transaction status.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "model_health", Type = "tool", Category = "analysis", Status = "deprecated", Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_read (scope: \"health\"). Formerly: returns composite health score.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "model_diff", Type = "tool", Category = "analysis", Status = "implemented", Description = "Compares model snapshots.", Required = false, Arguments = new List<ArgumentInfo>() },
            new CapabilityInfo { Name = "smart_table_create", Type = "tool", Category = "write", Status = "deprecated", Description = "[REMOVED - blocked from tools/list, not callable] Replaced by pbi_write_table. Formerly: creates table with nested objects atomically.", Required = false, Arguments = new List<ArgumentInfo>() },
            
            new CapabilityInfo
            {
                Name = "abis_inspect_excel_file",
                Type = "tool",
                Category = "other",
                Status = "deprecated",
                Description = "DEPRECATED: This tool is being migrated to abis-core-mcp. Use the Excel inspection tool from abis-core-mcp instead. Migration documentation available in docs/EXCEL_TOOL_MIGRATION_README.md. Original functionality: Inspect Excel file structure to discover sheets, columns, inferred data types, and sample rows BEFORE creating Power Query M expressions.",
                Required = false,
                Arguments = new List<ArgumentInfo>
                {
                    new ArgumentInfo { Name = "filePath", Type = "string", Required = true, Description = "Full path to the Excel file to inspect (e.g., 'C:\\Data\\file.xlsx')" },
                    new ArgumentInfo { Name = "sheetName", Type = "string", Required = false, Description = "Optional: Inspect a specific sheet by name. If omitted, the first sheet is used." },
                    new ArgumentInfo { Name = "includeColumns", Type = "boolean", Required = false, Description = "Optional: Include inferred columns/types and sample rows. Defaults to true." },
                    new ArgumentInfo { Name = "sampleRowCount", Type = "integer", Required = false, Description = "Optional: Number of sample rows to return (defaults to 3, min 0)." }
                }
            },
        };
    }
}

public class CapabilityListResult
{
    public List<CapabilityInfo> Capabilities { get; set; } = new();
    public Dictionary<string, CategorySummary> Categories { get; set; } = new();
    public CapabilitySummary Summary { get; set; } = new();
}

public class CapabilityInfo
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public bool Required { get; set; }
    public List<ArgumentInfo> Arguments { get; set; } = new();
}

public class ArgumentInfo
{
    public string Name { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public bool Required { get; set; }
    public string Description { get; set; } = string.Empty;
}

public class CategorySummary
{
    public int Count { get; set; }
    public string Description { get; set; } = string.Empty;
}

public class CapabilitySummary
{
    public int Total { get; set; }
    public int Implemented { get; set; }
    public int Planned { get; set; }
    public int Deprecated { get; set; }
    public int Alpha { get; set; }
}

