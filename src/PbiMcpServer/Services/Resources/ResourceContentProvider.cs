using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using PbiMcpServer.Capabilities;

namespace PbiMcpServer.Services.Resources;

public class ResourceContentProvider
{
    private readonly Dictionary<string, IMcpCapability> _capabilities;

    public ResourceContentProvider(Dictionary<string, IMcpCapability> capabilities)
    {
        _capabilities = capabilities;
    }

    public async Task<object?> GetResourceContentAsync(string uri, CancellationToken cancellationToken)
    {
        return uri switch
        {
            "model_schema" => await GetModelSchemaResourceAsync(cancellationToken),
            "dax_examples" => GetDaxExamplesResource(),
            "measure_catalog" => GetMeasureCatalogResource(),
            "relationship_schema" => GetRelationshipSchemaResource(),
            "relationship_best_practices" => GetRelationshipBestPracticesResource(),
            "powerquery_examples" => GetPowerQueryExamplesResource(),
            "report_schema" => GetReportSchemaResource(),
            "visual_schema" => GetVisualSchemaResource(),
            "visual_examples" => GetVisualExamplesResource(),
            "report_design_schema" => GetReportDesignSchemaResource(),
            _ => null
        };
    }

    private async Task<object?> GetModelSchemaResourceAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (_capabilities.TryGetValue("model.info", out var infoCapability))
            {
                var info = await infoCapability.HandleAsync(null, cancellationToken);
                if (info != null)
                {
                    if (_capabilities.TryGetValue("model.listTables", out var tablesCapability))
                    {
                        var tables = await tablesCapability.HandleAsync(null, cancellationToken);
                        return new
                        {
                            connected = true,
                            tables = tables
                        };
                    }
                }
            }

            return new
            {
                connected = false,
                message = "Not connected to a Power BI model. Use connect_model tool first."
            };
        }
        catch
        {
            return new
            {
                connected = false,
                message = "Not connected to a Power BI model. Use connect_model tool first."
            };
        }
    }

    private object GetDaxExamplesResource()
    {
        return new
        {
            syntax = new
            {
                measures = new[]
                {
                    "Total Sales = SUM(Sales[Amount])",
                    "Average Price = AVERAGE(Sales[Price])",
                    "Year over Year = CALCULATE([Total Sales], SAMEPERIODLASTYEAR('Date'[Date]))"
                },
                queries = new[]
                {
                    "EVALUATE 'Sales'",
                    "EVALUATE SUMMARIZE('Sales', 'Date'[Year], \"Total\", [Total Sales])",
                    "EVALUATE TOPN(10, 'Sales', [Total Sales], DESC)"
                }
            },
            patterns = new[]
            {
                "Time Intelligence: Use SAMEPERIODLASTYEAR, DATEADD, or custom date tables",
                "Filtering: Use CALCULATE with FILTER for complex conditions",
                "Aggregation: SUM, AVERAGE, COUNT, DISTINCTCOUNT for different aggregations"
            },
            bestPractices = new[]
            {
                "Use measures for calculations, not calculated columns when possible",
                "Avoid circular dependencies in measure definitions",
                "Use variables (VAR) for complex calculations to improve readability",
                "Prefer STARSCHEMA relationships over complex DAX relationships"
            }
        };
    }

    private object GetMeasureCatalogResource()
    {
        return new
        {
            commonMeasures = new[]
            {
                new { name = "Total Sales", pattern = "SUM([Amount])", category = "Financial" },
                new { name = "Total Units", pattern = "SUM([Quantity])", category = "Volume" },
                new { name = "Average Price", pattern = "AVERAGE([Price])", category = "Financial" },
                new { name = "Year over Year Growth", pattern = "CALCULATE([Measure], SAMEPERIODLASTYEAR(...))", category = "Time Intelligence" }
            },
            namingConventions = new[]
            {
                "Use PascalCase for measure names",
                "Prefix with category when needed (e.g., 'Sales Total', 'Cost Total')",
                "Use descriptive names that indicate calculation type"
            },
            formattingRules = new[]
            {
                "Currency: Use format string '$#,##0.00'",
                "Percentage: Use format string '0.00%'",
                "Whole numbers: Use format string '#,##0'",
                "Decimals: Use format string '#,##0.00'"
            },
            calculationTemplates = new[]
            {
                "Ratio: [Numerator] / [Denominator]",
                "Percentage: DIVIDE([Part], [Total], 0)",
                "Running Total: CALCULATE(SUM([Amount]), FILTER(ALL('Date'[Date]), 'Date'[Date] <= MAX('Date'[Date])))"
            }
        };
    }

    private object GetRelationshipSchemaResource()
    {
        return new
        {
            overview = "Power BI model relationships define how tables are connected in the data model.",
            fields = new
            {
                name = "Internal GUID relationship name (usually auto-generated)",
                fromTable = "Table on the 'from' side of the relationship",
                fromColumn = "Column on the 'from' side (foreign key)",
                toTable = "Destination table (primary key table)",
                toColumn = "Destination column (primary key)",
                isActive = "Whether the relationship is active (only one active relationship per table pair)",
                crossFilterDirection = "Filter direction: 'Single' (one-way) or 'Both' (bidirectional)"
            },
            cardinalities = new[]
            {
                "One-to-Many (1:*): Most common, one row in 'to' table matches many in 'from' table",
                "Many-to-One (*:1): Reverse of one-to-many",
                "One-to-One (1:1): Rare, each row matches exactly one row",
                "Many-to-Many (*:*): Requires bridge table, more complex"
            },
            bestPractices = new[]
            {
                "Use star schema design with fact and dimension tables",
                "Only one active relationship between two tables",
                "Use bidirectional filtering sparingly (performance impact)",
                "Ensure referential integrity between related tables",
                "Name relationships descriptively when possible"
            }
        };
    }

    private object GetRelationshipBestPracticesResource()
    {
        return new
        {
            starSchema = new
            {
                description = "Star schema is the recommended design pattern for Power BI models",
                rules = new[]
                {
                    "One fact table connected to multiple dimension tables",
                    "Dimension tables should have single-column primary keys",
                    "Fact tables contain foreign keys and measures",
                    "Avoid snowflake schemas (dimensions referencing other dimensions)",
                    "Use surrogate keys for dimension tables"
                },
                benefits = new[]
                {
                    "Simpler DAX queries",
                    "Better performance",
                    "Easier to understand and maintain",
                    "Reduced ambiguity in filter propagation"
                }
            },
            snowflakeRisks = new[]
            {
                "Snowflake schemas (dimensions referencing dimensions) can cause performance issues",
                "Multiple relationship paths can create ambiguity",
                "Filter propagation becomes complex and unpredictable",
                "DAX queries may become slower due to multiple joins",
                "Consider flattening snowflake dimensions into star schema"
            },
            joinPitfalls = new[]
            {
                "Avoid circular relationships between tables",
                "Only one active relationship should exist between two tables",
                "Inactive relationships require explicit USERELATIONSHIP() in DAX",
                "Multiple relationship paths can cause ambiguity",
                "Type mismatches between join columns cause errors",
                "Null values in foreign keys can break relationships"
            },
            bidirectionalFilterRisks = new[]
            {
                "Bidirectional filters (Both direction) can significantly impact performance",
                "Use sparingly and only when necessary",
                "Can cause unexpected filter propagation",
                "May create ambiguous filter paths",
                "Consider using Single direction and explicit DAX when possible",
                "Test performance impact before deploying to production"
            },
            manyToManyModeling = new[]
            {
                "Many-to-many relationships require bridge tables",
                "Bridge tables should contain unique combinations of keys",
                "Use bidirectional filtering carefully with M2M",
                "M2M relationships can cause performance issues",
                "Consider alternative designs if possible",
                "Document M2M relationships clearly for users"
            },
            rlsBoundaryRules = new[]
            {
                "RLS filters propagate through relationships",
                "Bidirectional relationships can affect RLS in both directions",
                "Inactive relationships don't propagate RLS filters",
                "Test RLS with all relationship configurations",
                "Document RLS implications for each relationship",
                "Consider security implications when changing relationship directions"
            },
            bestPractices = new[]
            {
                "Name relationships descriptively (e.g., 'Sales_Customer' not 'Relationship1')",
                "Document relationship purpose and business logic",
                "Use consistent naming conventions",
                "Review relationships regularly for optimization opportunities",
                "Monitor performance impact of bidirectional relationships",
                "Validate referential integrity where possible",
                "Use inactive relationships for alternative analysis paths",
                "Consider composite models for large datasets"
            },
            commonIssues = new[]
            {
                "Ambiguous filter paths: Multiple active relationships between tables",
                "Type mismatches: Joining columns with incompatible data types",
                "Null foreign keys: Breaking relationship integrity",
                "Circular dependencies: Creating filter loops",
                "Performance degradation: Too many bidirectional relationships"
            }
        };
    }

    private object GetPowerQueryExamplesResource()
    {
        return new
        {
            overview = "Power Query M is the functional language used to transform data in Power BI.",
            commonFunctions = new[]
            {
                "Table.TransformColumns: Transform column values",
                "Table.AddColumn: Add new calculated columns",
                "Table.SelectRows: Filter rows based on conditions",
                "Table.Group: Group and aggregate data",
                "Table.Join: Merge tables together"
            },
            examples = new[]
            {
                new
                {
                    name = "Load from Excel",
                    expression = "let\n    Source = Excel.Workbook(File.Contents(\"C:\\\\Data\\\\Sales.xlsx\"), null, true),\n    Sheet1_Sheet = Source{[Item=\"Sheet1\",Kind=\"Sheet\"]}[Data]\nin\n    Sheet1_Sheet"
                },
                new
                {
                    name = "Load from SQL Database",
                    expression = "let\n    Source = Sql.Database(\"server\", \"database\"),\n    Sales = Source{[Schema=\"dbo\",Item=\"Sales\"]}[Data]\nin\n    Sales"
                },
                new
                {
                    name = "Transform and Filter",
                    expression = "let\n    Source = ...\n    FilteredRows = Table.SelectRows(Source, each [Amount] > 1000),\n    ChangedType = Table.TransformColumnTypes(FilteredRows, {{\"Amount\", type number}})\nin\n    ChangedType"
                },
                new
                {
                    name = "Add Calculated Column",
                    expression = "let\n    Source = ...\n    AddedColumn = Table.AddColumn(Source, \"FullName\", each [FirstName] & \" \" & [LastName])\nin\n    AddedColumn"
                }
            },
            patterns = new[]
            {
                "Always use 'let...in' structure for readability",
                "Use descriptive variable names for intermediate steps",
                "Chain transformations using comma-separated steps",
                "Handle errors with try...otherwise constructs",
                "Use Table.Buffer() for small tables that are referenced multiple times"
            },
            bestPractices = new[]
            {
                "Keep transformations simple and readable",
                "Use query folding when possible (push operations to source)",
                "Avoid unnecessary column operations",
                "Use parameters for connection strings and file paths",
                "Document complex transformations with comments"
            }
        };
    }

    private object GetReportSchemaResource()
    {
        return new
        {
            overview = "Power BI reports contain pages, visuals, filters, and layout metadata stored in the PBIX layout.json file.",
            structure = new
            {
                reports = "Top-level container for all reports in the PBIX",
                pages = "Individual report pages (sections) containing visuals",
                visuals = "Visual containers on each page (charts, tables, text boxes, etc.)",
                filters = "Report-level and page-level filters",
                bookmarks = "Saved view states and navigation points",
                interactions = "Visual interaction settings (cross-filtering, highlighting)"
            },
            access = new
            {
                method = "Extract layout.json from PBIX (ZIP archive)",
                location = "Report/Layout file inside PBIX",
                format = "JSON structure with sections array"
            }
        };
    }

    private object GetVisualSchemaResource()
    {
        return new
        {
            overview = "Visuals are containers on report pages that display data or content.",
            visualTypes = new[]
            {
                "clusteredBarChart, columnChart, lineChart, areaChart",
                "table, matrix, card, multiRowCard",
                "slicer, filterPane",
                "textbox, image, shape",
                "map, filledMap",
                "gauge, kpi, funnel"
            },
            structure = new
            {
                id = "Unique visual identifier",
                type = "Visual type (e.g., 'clusteredBarChart')",
                dataFields = "Data bindings (category, values, legend, etc.)",
                daxBindings = "DAX expressions used in the visual",
                filters = "Filters applied to the visual",
                format = "Formatting and styling properties",
                layout = "Position and size (x, y, width, height)"
            },
            dataRoles = new
            {
                category = "X-axis or row grouping field",
                values = "Y-axis or measure values",
                legend = "Series grouping field",
                tooltips = "Tooltip fields",
                smallMultiples = "Small multiple grouping"
            }
        };
    }

    private object GetVisualExamplesResource()
    {
        return new
        {
            barChart = new
            {
                type = "clusteredBarChart",
                dataFields = new
                {
                    category = new[] { "Products[ProductName]" },
                    values = new[] { "Total Sales" }
                },
                description = "Bar chart showing sales by product"
            },
            table = new
            {
                type = "table",
                dataFields = new
                {
                    values = new[] { "Products[ProductName]", "Total Sales", "Total Quantity" }
                },
                description = "Table showing product details with measures"
            },
            slicer = new
            {
                type = "slicer",
                dataFields = new
                {
                    category = new[] { "Date[Year]" }
                },
                description = "Slicer for filtering by year"
            }
        };
    }

    private object GetReportDesignSchemaResource()
    {
        return new
        {
            overview = "Complete report design metadata including all pages, visuals, filters, interactions, and layout information.",
            components = new
            {
                pages = "All report pages with their properties",
                visuals = "All visuals across all pages",
                filters = "Report-level, page-level, and visual-level filters",
                interactions = "Cross-filtering and highlighting settings",
                bookmarks = "Saved view states",
                layout = "Overall report layout and theme settings"
            },
            useCases = new[]
            {
                "Audit unused fields and measures",
                "Refactor report structure",
                "Document visual dependencies",
                "Generate report documentation",
                "Detect broken visuals",
                "Analyze filter propagation",
                "Optimize report performance"
            }
        };
    }
}

